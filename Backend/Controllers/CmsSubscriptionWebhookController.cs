using System;
using System.Data;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using AuthDemo.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Controllers;

// =====================================================
// PAYMENTS - CMS OWNER CASHFREE WEBHOOK CONTROLLER
//
// 1. Verify webhook signature.
// 2. Save webhook JSON in the durable inbox.
// 3. Prevent duplicate event records.
// 4. Reconcile PAYMENT_SUCCESS_WEBHOOK events.
// 5. Retry events that have not been processed.
//
// IMPORTANT:
// CMS subscription payments only.
// Hospital patient billing is separate.
// =====================================================

[ApiController]
[Route("api/cms/subscription-payments/webhook")]
public sealed class CmsSubscriptionWebhookController
    : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly CmsCashfreeWebhookVerifier _verifier;
    private readonly IConfiguration _configuration;
    private readonly CmsCashfreeReconciliationService
        _reconciliation;
    private readonly ILogger<CmsSubscriptionWebhookController>
        _logger;
    private readonly IHostEnvironment? _environment;

    // =====================================================
    // PAYMENTS - DEPENDENCY INJECTION
    // =====================================================

    public CmsSubscriptionWebhookController(
        AppDbContext db,
        CmsCashfreeWebhookVerifier verifier,
        IConfiguration configuration,
        CmsCashfreeReconciliationService reconciliation,
        ILogger<CmsSubscriptionWebhookController> logger,
        IServiceScopeFactory scopeFactory,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _verifier = verifier;
        _configuration = configuration;
        _reconciliation = reconciliation;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _environment = environment;
    }

    // =====================================================
    // PAYMENTS - RECEIVE CASHFREE WEBHOOK
    // =====================================================

    [AllowAnonymous]
    [HttpPost]
    [HttpPost("{webhookMode}")]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Receive(string? webhookMode = null)
    {
        Response.Headers["Cache-Control"] = "no-store";
        // =================================================
        // PAYMENTS - SERVER-CONTROLLED MERCHANT MODE
        // =================================================

        // Must be explicitly configured per webhook endpoint.
        // Never infer Test/Live from an untrusted request body or header.
        var mode = webhookMode ?? _configuration[
            "Payments:CmsOwner:WebhookMode"];

        if (!PaymentModePolicy.IsValidMode(mode))
        {
            return StatusCode(503, new
            {
                message = "Invalid CMS webhook configuration."
            });
        }

        if (!IsFinancialEnvironmentAllowed(_db, mode))
        {
            _logger.LogWarning("Rejected CMS webhook for disallowed environment mode. Mode={Mode}", mode);
            return StatusCode(503, new
            {
                received = false,
                message = PaymentModePolicy.GetEnvironmentMismatchMessage(_configuration, mode, _environment)
            });
        }

        // =================================================
        // PAYMENTS - READ CASHFREE HEADERS
        // =================================================

        var signatures = Request.Headers["x-webhook-signature"];
        var timestamps = Request.Headers["x-webhook-timestamp"];
        if (signatures.Count != 1 || timestamps.Count != 1)
            return Unauthorized(new { message = "Exactly one signature and timestamp are required." });
        var signature = signatures.ToString();
        var timestamp = timestamps.ToString();
        if (string.IsNullOrWhiteSpace(signature) || string.IsNullOrWhiteSpace(timestamp))
            return Unauthorized(new { message = "Missing Cashfree signature or timestamp." });

        // =================================================
        // PAYMENTS - READ ORIGINAL REQUEST BODY
        // =================================================

        const int maxBytes = 1024 * 1024;
        if (Request.ContentLength > maxBytes) return StatusCode(413);
        using var body = new MemoryStream();
        var buffer = new byte[8192];
        var ct = HttpContext.RequestAborted;
        int read;
        while ((read = await Request.Body.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            if (body.Length + read > maxBytes) return StatusCode(413);
            body.Write(buffer, 0, read);
        }
        var rawBytes = body.ToArray();
        string rawBody;
        try { rawBody = new UTF8Encoding(false, true).GetString(rawBytes); }
        catch (DecoderFallbackException) { return BadRequest(new { message = "Invalid UTF-8 webhook body." }); }

        // =================================================
        // PAYMENTS - VERIFY WEBHOOK SIGNATURE
        //
        // Never save or process an unverified webhook.
        // =================================================

        if (!_verifier.Verify(
                rawBody,
                signature,
                timestamp,
                mode))
        {
            return Unauthorized(new
            {
                message =
                    "Invalid Cashfree webhook signature."
            });
        }

        // =================================================
        // PAYMENTS - VALIDATE EVENT ID
        // =================================================

        // Scope the durable inbox identity to Cashfree; retain historical events.
        // Hash the exact signed body, not the delivery timestamp (which may change).
        var eventId = "cashfree:" + Convert.ToHexString(
            SHA256.HashData(rawBytes));

        // =================================================
        // PAYMENTS - PARSE EVENT TYPE
        // =================================================

        string eventType;

        try
        {
            using var document = JsonDocument.Parse(
                rawBody);

            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty(
                    "type",
                    out var eventElement) ||
                eventElement.ValueKind !=
                    JsonValueKind.String)
            {
                return BadRequest(new
                {
                    message =
                        "Cashfree event type is missing."
                });
            }

            eventType = eventElement.GetString() ?? "";

            if (string.IsNullOrWhiteSpace(eventType) ||
                eventType.Length > 100)
            {
                return BadRequest(new
                {
                    message =
                        "Invalid Cashfree event type."
                });
            }
        }
        catch (JsonException)
        {
            return BadRequest(new
            {
                message =
                    "Invalid Cashfree webhook JSON."
            });
        }

        // =================================================
        // PAYMENTS - CHECK EXISTING EVENT
        // =================================================

        var existing = await _db.CmsPaymentWebhookEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.EventId == eventId &&
                x.Mode == mode);

        if (existing != null)
        {
            // Do not allow the same event ID to be reused
            // for a different event type or payload.

            if (existing.EventType != eventType ||
                existing.PayloadJson != rawBody)
            {
                return Conflict(new
                {
                    message =
                        "Webhook event ID has conflicting content."
                });
            }

            return await ReconcileEventAsync(
                existing.Id,
                eventId,
                eventType,
                true);
        }

        // =================================================
        // PAYMENTS - CREATE DURABLE WEBHOOK RECORD
        // =================================================

        var record = new CmsPaymentWebhookEvent
        {
            EventId = eventId,
            EventType = eventType,
            Mode = mode,

            // PAYMENTS - STORE ORIGINAL JSON
            PayloadJson = rawBody,

            ProcessingStatus = "Received",
            AttemptCount = 0,
            ReceivedAt = DateTime.UtcNow
        };

        _db.CmsPaymentWebhookEvents.Add(record);

        // =================================================
        // PAYMENTS - SAVE WEBHOOK EVENT
        // =================================================

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // A concurrent request may have inserted
            // the same webhook event first.
            //
            // Detach the failed insert before continuing.

            _db.Entry(record).State =
                EntityState.Detached;

            var duplicate =
                await _db.CmsPaymentWebhookEvents
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x =>
                        x.EventId == eventId &&
                        x.Mode == mode);

            if (duplicate == null)
            {
                // Not a duplicate-key error.
                // Preserve the original failure.
                throw;
            }

            if (duplicate.EventType != eventType ||
                duplicate.PayloadJson != rawBody)
            {
                return Conflict(new
                {
                    message =
                        "Webhook event ID has conflicting content."
                });
            }

            return await ReconcileEventAsync(
                duplicate.Id,
                eventId,
                eventType,
                true);
        }

        // =================================================
        // PAYMENTS - RECONCILE NEW EVENT
        // =================================================

        return await ReconcileEventAsync(
            record.Id,
            eventId,
            eventType,
            false);
    }

    // =====================================================
    // PAYMENTS - PROCESS STORED WEBHOOK EVENT
    //
    // Only PAYMENT_SUCCESS_WEBHOOK is eligible for payment
    // reconciliation in the current service.
    //
    // Other events are stored for future processing.
    // =====================================================

    private async Task<IActionResult> ReconcileEventAsync(
        long recordId,
        string eventId,
        string eventType,
        bool duplicate)
    {
        // Apply duplicate protection to ALL event types, not only PAYMENT_SUCCESS_WEBHOOK.
        var alreadyStored = await _db.CmsPaymentWebhookEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == recordId);

        if (alreadyStored == null)
            return StatusCode(503, new { message = "Webhook record missing." });

        if (!IsFinancialEnvironmentAllowed(_db, alreadyStored.Mode))
            return StatusCode(503, new
            {
                received = true,
                eventId,
                message = "Webhook mode does not match the financial database environment."
            });

        // A signed dispute notification is only inbox evidence. No unverified
        // payload fields are mapped to a purchase, dispute or financial record.
        if (IsDisputeNotification(eventType))
            return await HoldDisputeNotificationAsync(alreadyStored, eventId, duplicate);

        if (alreadyStored.ProcessingStatus == "Processed" && eventType == "PAYMENT_SUCCESS_WEBHOOK")
        {
            if (!await ActivateVerifiedInitialPurchaseAsync(recordId))
                return StatusCode(503, new { received = true, eventId, paymentReconciled = true, activationPending = true, message = "Payment reconciled but initial subscription activation is pending. Do not pay again." });
            await PublishSubscriptionPaymentAsync(recordId);
        }

        if (alreadyStored.ProcessingStatus == "Processed")
            return Ok(new
            {
                received = true,
                duplicate = true,
                eventId,
                processingStatus = "Processed",
                message = "Webhook already processed."
            });

        if (eventType == "REFUND_STATUS_WEBHOOK")
        {
            // Extract identifiers only from the signature-verified, stored payload.
            string? refundId;
            string? paymentId;
            decimal? refundAmount;
            string? refundCurrency;
            string? refundStatus;
            string? orderId;
            try
            {
                using var refundDoc = JsonDocument.Parse(alreadyStored.PayloadJson);
                if (!refundDoc.RootElement.TryGetProperty("data", out var data) ||
                    data.ValueKind != JsonValueKind.Object ||
                    !data.TryGetProperty("refund", out var entity) ||
                    entity.ValueKind != JsonValueKind.Object)
                    return StatusCode(503, new { message = "Refund payload requires reconciliation." });

                refundId = ReadJsonString(entity, "refund_id");
                paymentId = ReadJsonString(entity, "cf_payment_id");
                orderId = ReadJsonString(entity, "order_id");
                refundCurrency = ReadJsonString(entity, "refund_currency");
                refundStatus = ReadJsonString(entity, "refund_status");
                refundAmount = ReadDecimal(entity, "refund_amount");
            }
            catch (JsonException)
            {
                return StatusCode(503, new { message = "Invalid refund webhook JSON." });
            }

            // Cashfree amounts are in major currency units (INR), not paise.
            if (string.IsNullOrWhiteSpace(refundId) ||
                string.IsNullOrWhiteSpace(orderId) ||
                !refundAmount.HasValue || refundAmount.Value <= 0 || refundCurrency != "INR" ||
                refundStatus is not ("SUCCESS" or "FAILED"))
                return StatusCode(503, new { message = "Refund details or final status require reconciliation." });

            // Resolve the original refund and credential, then independently fetch
            // its current gateway state outside the SQL transaction.
            var ct = HttpContext.RequestAborted;
            var candidates = await _db.CmsSubscriptionRefunds.AsNoTracking()
                .Where(x => x.GatewayRefundId == refundId && x.Mode == alreadyStored.Mode)
                .Take(2).ToListAsync(ct);
            if (candidates.Count != 1)
                return StatusCode(503, new { message = "Unique original refund required." });
            var originalRefund = candidates[0];
            var originalPurchase = await _db.SubscriptionPurchases.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == originalRefund.SubscriptionPurchaseId, ct);
            if (originalPurchase == null || !originalPurchase.HasVerifiedCashfreePayment ||
                originalPurchase.GatewayMode != alreadyStored.Mode ||
                originalPurchase.GatewayOrderId != orderId ||
                originalPurchase.GatewayPaymentId != originalRefund.GatewayPaymentId ||
                originalRefund.Amount != refundAmount ||
                (paymentId != null && paymentId != originalPurchase.GatewayPaymentId))
                return StatusCode(503, new { message = "Original refund context mismatch." });
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var gateway = scope.ServiceProvider.GetRequiredService<CmsSubscriptionCashfreeService>();
                var remote = await gateway.FetchRefundAsync(alreadyStored.Mode, orderId!, refundId!,
                    originalPurchase.CashfreeCredentialId!.Value, ct);
                if (ReadJsonString(remote, "refund_id") != refundId ||
                    ReadJsonString(remote, "order_id") != orderId ||
                    ReadJsonString(remote, "cf_payment_id") != originalPurchase.GatewayPaymentId ||
                    ReadJsonString(remote, "refund_currency") != "INR" ||
                    ReadDecimal(remote, "refund_amount") != originalRefund.Amount ||
                    ReadJsonString(remote, "refund_status") != refundStatus)
                    return StatusCode(503, new { message = "Independent refund evidence differs; reconciliation required." });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning("CMS refund verification unavailable. RecordId={RecordId}, ErrorType={ErrorType}", recordId, ex.GetType().Name);
                return StatusCode(503, new { message = "Refund verification unavailable; reservation retained." });
            }

            // The gateway refund ID is authoritative. Never guess which partial
            // refund is intended from the payment ID or the newest request.
            // Lock both records to serialize concurrent webhook deliveries.
            await using var tx = await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable);

            var refundEvent = (await _db.CmsPaymentWebhookEvents
                .FromSqlInterpolated(
                    $"SELECT * FROM CmsPaymentWebhookEvents WHERE Id = {recordId} FOR UPDATE")
                .ToListAsync())
                .SingleOrDefault();

            if (refundEvent == null)
            {
                await tx.RollbackAsync();
                return StatusCode(503, new { message = "Refund webhook record missing." });
            }

            // Never apply evidence from a webhook whose stored identity changed
            // between the initial read and the database lock.
            if (refundEvent.EventId != alreadyStored.EventId ||
                refundEvent.EventType != alreadyStored.EventType ||
                refundEvent.Mode != alreadyStored.Mode ||
                refundEvent.PayloadJson != alreadyStored.PayloadJson)
            {
                await tx.RollbackAsync();
                return StatusCode(503, new { message = "Refund webhook changed during processing." });
            }

            if (refundEvent.ProcessingStatus == "Processed")
            {
                await tx.CommitAsync();
                return Ok(new
                {
                    received = true,
                    duplicate = true,
                    eventId,
                    processingStatus = "Processed"
                });
            }

            var savedRefund = (await _db.CmsSubscriptionRefunds
                .FromSqlInterpolated(
                    $"SELECT * FROM CmsSubscriptionRefunds WHERE Id = {originalRefund.Id} FOR UPDATE")
                .ToListAsync())
                .SingleOrDefault();

            if (savedRefund == null || savedRefund.Mode != refundEvent.Mode ||
                savedRefund.GatewayRefundId != refundId ||
                savedRefund.SubscriptionPurchaseId != originalRefund.SubscriptionPurchaseId ||
                savedRefund.GatewayPaymentId != originalRefund.GatewayPaymentId)
            {
                await tx.RollbackAsync();
                // Keep event in durable inbox. The API response may have timed out
                // before its refund ID was persisted; reconcile with Cashfree first.
                return StatusCode(503, new
                {
                    message =
                    "CMS refund ID not linked for this mode; reconciliation required."
                });
            }

            var purchase = await _db.SubscriptionPurchases
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == savedRefund.SubscriptionPurchaseId);

            if (purchase == null || !purchase.HasVerifiedCashfreePayment ||
                purchase.CashfreeCredentialId != originalPurchase.CashfreeCredentialId ||
                !IsFinancialEnvironmentAllowed(_db, refundEvent.Mode) || purchase.GatewayMode != refundEvent.Mode ||
                purchase.GatewayOrderId != orderId ||
                string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
                (!string.IsNullOrWhiteSpace(paymentId) && purchase.GatewayPaymentId != paymentId) ||
                savedRefund.Amount != refundAmount.Value ||
                (!string.IsNullOrWhiteSpace(savedRefund.GatewayPaymentId) &&
                 savedRefund.GatewayPaymentId != purchase.GatewayPaymentId))
            {
                await tx.RollbackAsync();
                return StatusCode(503, new
                {
                    message =
                    "Refund payment identity or amount does not match its CMS purchase."
                });
            }

            // A contradictory terminal result requires review; a failed refund
            // might already have released funds for a different request.
            if ((savedRefund.Status == "processed" && refundStatus != "SUCCESS") ||
                (savedRefund.Status == "failed" && refundStatus != "FAILED"))
                return StatusCode(503, new { message = "Conflicting terminal refund evidence; manual review required." });
            var now = DateTime.UtcNow;
            paymentId = purchase.GatewayPaymentId;
            if (refundStatus == "SUCCESS")
            {
                savedRefund.Status = "processed";
                savedRefund.CompletedAt ??= now;
            }
            else if (savedRefund.Status != "processed")
            {
                savedRefund.Status = "failed";
            }

            savedRefund.GatewayPaymentId ??= paymentId;
            refundEvent.GatewayPaymentId = paymentId;
            refundEvent.GatewayOrderId = purchase.GatewayOrderId;
            refundEvent.SubscriptionPurchaseId = purchase.Id;
            refundEvent.ProcessingStatus = "Processed";
            refundEvent.ProcessedAt = now;
            if (refundEvent.AttemptCount < int.MaxValue) refundEvent.AttemptCount++;

            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return Ok(new
            {
                received = true,
                duplicate,
                eventId,
                processingStatus = "Processed",
                refundId
            });
        }

        // Disputes and automatic refunds require provider-side reconciliation.
        // Do not apply an unconfirmed payload shape to financial records.
        if (eventType.Contains("DISPUTE", StringComparison.OrdinalIgnoreCase) ||
            eventType.Contains("CHARGEBACK", StringComparison.OrdinalIgnoreCase) ||
            eventType.Contains("REFUND", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(503, new
            {
                received = true,
                eventId,
                processingStatus = "ReconciliationPending",
                message = "Event stored; dedicated Cashfree reconciliation required."
            });
        }

        if (eventType != "PAYMENT_SUCCESS_WEBHOOK")
        {
            return Ok(new
            {
                received = true,
                duplicate,
                eventId,
                eventType,
                processingStatus = "Received",
                message =
                    "Webhook stored. Event is not eligible for payment reconciliation."
            });
        }

        // =================================================
        // PAYMENTS - CHECK IF ALREADY PROCESSED
        // =================================================

        var stored = await _db.CmsPaymentWebhookEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == recordId);

        if (stored == null)
        {
            return StatusCode(503, new
            {
                received = false,
                message =
                    "Webhook record could not be retrieved."
            });
        }

        if (stored.ProcessingStatus == "Processed")
        {
            if (!await ActivateVerifiedInitialPurchaseAsync(recordId))
                return StatusCode(503, new { received = true, eventId, paymentReconciled = true, activationPending = true, message = "Payment reconciled but initial subscription activation is pending. Do not pay again." });
            await PublishSubscriptionPaymentAsync(recordId);
            return Ok(new
            {
                received = true,
                duplicate = true,
                eventId,
                processingStatus = "Processed",
                message =
                    "Webhook payment was already reconciled."
            });
        }

        // =================================================
        // PAYMENTS - VERIFY AND RECONCILE PAYMENT
        //
        // The reconciliation service:
        // - Extracts Cashfree payment/order IDs.
        // - Checks the matching subscription purchase.
        // - Independently verifies successful payment.
        // - Checks amount and gateway mode.
        // - Updates verified payment information.
        // =====================================================

        string result;

        try
        {
            result = await _reconciliation.ProcessAsync(
                recordId);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "CMS Cashfree reconciliation failed. EventId={EventId}, RecordId={RecordId}",
                eventId,
                recordId);

            // Return 503 so the gateway can retry.
            // Do not report success on an exception.

            return StatusCode(503, new
            {
                received = true,
                eventId,
                processingStatus =
                    "ReconciliationPending",
                message =
                    "Webhook saved but payment reconciliation failed."
            });
        }

        // =================================================
        // PAYMENTS - SUCCESSFUL RECONCILIATION
        // =====================================================

        if (result == "Processed" ||
            result == "AlreadyProcessed")
        {
            if (!await ActivateVerifiedInitialPurchaseAsync(recordId))
                return StatusCode(503, new { received = true, eventId, paymentReconciled = true, activationPending = true, message = "Payment reconciled but initial subscription activation is pending. Do not pay again." });
            await PublishSubscriptionPaymentAsync(recordId);
            return Ok(new
            {
                received = true,
                duplicate,
                eventId,
                processingStatus = "Processed",
                reconciliation = result,
                message =
                    "Cashfree webhook reconciled; check purchase status for payment mode and activation details."
            });
        }

        // =================================================
        // PAYMENTS - INCOMPLETE RECONCILIATION
        //
        // Do not mark the webhook as processed.
        // Do not mark the subscription as activated.
        // =====================================================

        _logger.LogWarning(
            "CMS Cashfree webhook reconciliation incomplete. EventId={EventId}, Result={Result}",
            eventId,
            result);

        return StatusCode(503, new
        {
            received = true,
            duplicate,
            eventId,
            processingStatus =
                "ReconciliationPending",
            reconciliation = result,
            message =
                "Webhook stored but payment reconciliation is incomplete."
        });
    }

    private static bool IsDisputeNotification(string eventType) =>
        eventType.Contains("DISPUTE", StringComparison.OrdinalIgnoreCase) ||
        eventType.Contains("CHARGEBACK", StringComparison.OrdinalIgnoreCase);

    // Reuse the durable inbox. The signature verifier authenticates an eligible
    // CMS credential, but does not expose its ID. Do not infer original merchant
    // attribution or a verified dispute outcome from that signature alone.
    private async Task<IActionResult> HoldDisputeNotificationAsync(
        CmsPaymentWebhookEvent snapshot, string eventId, bool duplicate)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var ct = HttpContext.RequestAborted;
        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);
            var stored = (await _db.CmsPaymentWebhookEvents.FromSqlInterpolated(
                $"SELECT * FROM CmsPaymentWebhookEvents WHERE Id = {snapshot.Id} FOR UPDATE")
                .ToListAsync(ct))
                .SingleOrDefault();
            if (stored == null || stored.EventId != eventId ||
                stored.EventId != snapshot.EventId || stored.Mode != snapshot.Mode ||
                stored.EventType != snapshot.EventType || stored.PayloadJson != snapshot.PayloadJson ||
                !stored.EventId.StartsWith("cashfree:", StringComparison.Ordinal) ||
                !IsDisputeNotification(stored.EventType))
                return StatusCode(503, new { received = false, message = "Dispute inbox identity requires review." });

            // Preserve historical processed records and never overwrite an
            // already-established financial outcome. New events remain unprocessed.
            if (stored.ProcessingStatus != "Processed")
            {
                stored.ProcessingStatus = "ReviewRequired";
                stored.LastError = "CMS dispute contract and original merchant attribution require verification.";
                await _db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            // Keep a non-success response until dedicated dispute processing is
            // available. Duplicate deliveries reuse the same inbox record.
            return StatusCode(503, new
            {
                received = true,
                stored = true,
                duplicate,
                eventId,
                recordId = stored.Id,
                processingStatus = stored.ProcessingStatus,
                requiresManualReview = true,
                disputeEvidenceVerified = false,
                originalMerchantAttributionVerified = false,
                financialProcessingConfirmed = false,
                message = "Dispute notification retained; dedicated reconciliation is not enabled."
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning("CMS dispute inbox review failed. RecordId={RecordId}, ErrorType={ErrorType}",
                snapshot.Id, ex.GetType().Name);
            return StatusCode(503, new
            {
                received = true,
                eventId,
                message = "Dispute review status could not be confirmed; reconcile stored inbox record."
            });
        }
    }

    // Activate an INITIAL purchase only after the existing reconciliation service
    // has independently verified Cashfree payment success and marked the event Processed.
    // Renewal/upgrade activation remains in their existing dedicated workflows.
    // This must be consistent with the activation logic used by the verify API.
    private async Task<bool> ActivateVerifiedInitialPurchaseAsync(long eventRecordId)
    {
        try
        {
            return await RecoverVerifiedInitialPurchaseAsync(eventRecordId);
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Payment reconciliation has already committed. Do not undo it
            // or tell the Admin to create a new payment when activation fails.
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex, "CMS subscription activation requires recovery. EventRecordId={EventRecordId}", eventRecordId);
            return false;
        }
    }

    private async Task<bool> RecoverVerifiedInitialPurchaseAsync(long eventRecordId)
    {
        _db.ChangeTracker.Clear();
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var webhook = await _db.CmsPaymentWebhookEvents.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == eventRecordId);
        if (webhook == null || webhook.ProcessingStatus != "Processed" ||
            webhook.EventType != "PAYMENT_SUCCESS_WEBHOOK" || !webhook.SubscriptionPurchaseId.HasValue)
            return false;

        // Both modes may activate only in their designated financial environment.
        if (!IsFinancialEnvironmentAllowed(_db, webhook.Mode) ||
            string.IsNullOrWhiteSpace(webhook.PayloadJson) ||
            webhook.EventId != "cashfree:" + Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(webhook.PayloadJson)))) return false;

        var purchase = (await _db.SubscriptionPurchases
            .FromSqlInterpolated($"SELECT * FROM SubscriptionPurchases WHERE Id = {webhook.SubscriptionPurchaseId.Value} FOR UPDATE")
            .ToListAsync())
            .SingleOrDefault();
        if (purchase == null || purchase.GatewayOrderId != webhook.GatewayOrderId ||
            purchase.GatewayPaymentId != webhook.GatewayPaymentId ||
            purchase.GatewayMode != webhook.Mode ||
             !purchase.HasVerifiedCashfreePayment)
            return false;

        if (!await HasOriginalCredentialAsync(_db, purchase)) return false;
        if (purchase.PurchaseType is not ("Initial" or "Renewal" or "Upgrade")) return false;
        // Step 7 may already have activated the purchase in its own transaction.
        // Never create a second entitlement on duplicate webhook delivery.
        if (purchase.ActivatedAt.HasValue)
        {
            await tx.CommitAsync();
            return true;
        }
        if (purchase.PurchaseType != "Initial")
        {
            await tx.CommitAsync();
            return true;
        }

        // Previously paid onboarding purchases without an Admin or hospital
        // are handled by the existing SuperAdmin onboarding workflow.
        if (!purchase.HospitalId.HasValue &&
            ((purchase.AdminCreationStatus == "Pending" && !purchase.AdminUserId.HasValue) ||
             (purchase.AdminCreationStatus == "Created" && purchase.AdminUserId is > 0)))
        {
            await tx.CommitAsync();
            return true;
        }

        if (purchase.AdminCreationStatus != "Created" ||
            purchase.AdminUserId is not > 0 || purchase.HospitalId is not > 0 ||
            purchase.SubscriptionPlanId <= 0 || purchase.Amount <= 0 || !purchase.PurchasedIncludesCms ||
            purchase.PurchasedMaxBranches is < 1 or > 10000 ||
            purchase.PurchasedDailyAppointmentLimit is < 1 or > 1000000 ||
            purchase.PurchasedDurationMonths is not (1 or 3 or 6 or 12))
            return false;

        var admin = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == purchase.AdminUserId.Value && x.Role == "Admin" &&
            x.IsActive && x.EmailVerified && !x.MustChangePassword && x.HospitalId == purchase.HospitalId);
        if (admin == null) return false;

        if (await _db.SubscriptionPurchases.AnyAsync(x => x.Id != purchase.Id &&
                x.GatewayPaymentId == purchase.GatewayPaymentId) ||
            await _db.CmsSubscriptionRefunds.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id && x.Status != "failed") ||
            await _db.CmsSubscriptionDisputes.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id || x.GatewayPaymentId == purchase.GatewayPaymentId) ||
            !await _db.Hospitals.AnyAsync(x => x.Id == purchase.HospitalId) ||
            !await _db.SubscriptionPlans.AnyAsync(x => x.Id == purchase.SubscriptionPlanId))
            return false;

        var exists = await _db.ClinicSubscriptions.AnyAsync(x => x.HospitalId == purchase.HospitalId);
        if (exists) return false; // Never create a second initial subscription.

        var now = DateTime.UtcNow;
        _db.ClinicSubscriptions.Add(new ClinicSubscription
        {
            HospitalId = purchase.HospitalId.Value,
            SubscriptionPlanId = purchase.SubscriptionPlanId,
            StartDate = now,
            EndDate = now.AddMonths(purchase.PurchasedDurationMonths),
            Amount = purchase.Amount,
            Status = "Active",
            IncludesCms = purchase.PurchasedIncludesCms,
            IncludesLab = purchase.PurchasedIncludesLab,
            IncludesPharmacy = purchase.PurchasedIncludesPharmacy,
            PurchasedMaxBranches = purchase.PurchasedMaxBranches,
            PurchasedDailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            CreatedByUserId = admin.Id,
            CreatedAt = now
        });
        purchase.ActivatedAt = now;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    // Best-effort dashboard delivery only after the financial commit.
    // A fresh scope prevents notification writes from affecting payment state.
    private async Task PublishSubscriptionPaymentAsync(long eventRecordId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var webhook = await db.CmsPaymentWebhookEvents.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == eventRecordId, ct);
            if (webhook == null || !IsFinancialEnvironmentAllowed(db, webhook.Mode) ||
                webhook.ProcessingStatus != "Processed" ||
                webhook.EventType != "PAYMENT_SUCCESS_WEBHOOK" ||
                !webhook.SubscriptionPurchaseId.HasValue ||
                !webhook.EventId.StartsWith("cashfree:", StringComparison.Ordinal))
                return;
            var purchaseId = webhook.SubscriptionPurchaseId.Value;
            var purchase = await db.SubscriptionPurchases.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == purchaseId, ct);
            if (purchase == null || !purchase.HasVerifiedCashfreePayment || purchase.GatewayMode != webhook.Mode ||
                purchase.GatewayOrderId != webhook.GatewayOrderId ||
                purchase.GatewayPaymentId != webhook.GatewayPaymentId ||
                purchase.PaymentStatus != "Paid" || !purchase.IsGatewayPaymentVerified ||
                !purchase.GatewayVerifiedAt.HasValue || !purchase.PaidAt.HasValue ||
                purchase.CashfreeCredentialId is null or <= 0 || purchase.Amount <= 0m ||
                string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
                string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
                purchase.PurchaseType is not ("Initial" or "Renewal" or "Upgrade"))
                return;

            var recipients = await db.Users.AsNoTracking()
                .Where(x => x.IsActive && (x.Role == "SuperAdmin" ||
                    (x.Role == "Admin" && x.Id == purchase.AdminUserId &&
                     x.HospitalId == purchase.HospitalId)))
                .Select(x => x.Id).Distinct().ToListAsync(ct);
            if (!await HasOriginalCredentialAsync(db, purchase)) return;
            var title = PaymentModePolicy.GetNotificationTitle("Subscription payment received", webhook.Mode);
            // Stable text: activation may occur later, so do not include mutable status.
            var message = PaymentModePolicy.GetNotificationMessage(FormattableString.Invariant(
                $"Cashfree subscription payment INR {purchase.Amount:F2} recorded for hospital {purchase.HospitalId}, purchase {purchase.Id}."), webhook.Mode);
            foreach (var userId in recipients)
            {
                var target = userId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (await db.Notifications.AnyAsync(x => x.PatientId == null &&
                    x.TargetUsers == target && x.TargetRoles == null &&
                    x.Title == title && x.Message == message, ct))
                    continue;
                db.Notifications.Add(new Notification
                {
                    Title = title,
                    Message = message,
                    TargetUsers = target,
                    IsRead = false,
                    IsSent = true,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Subscription payment committed; dashboard notification failed. EventRecordId={EventRecordId}", eventRecordId);
        }
    }

    private bool IsFinancialEnvironmentAllowed(AppDbContext db, string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, db, mode, _environment);

    private static async Task<bool> HasOriginalCredentialAsync(AppDbContext db, SubscriptionPurchase purchase)
    {
        var credential = await db.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == purchase.CashfreeCredentialId &&
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == purchase.GatewayMode);
        return credential != null && credential.IsVerified && credential.HasStoredCredentials() &&
            PaymentModePolicy.IsModeAllowed(purchase.GatewayMode, credential.Mode);
    }

    private static decimal? ReadDecimal(JsonElement entity, string name)
    {
        if (!entity.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(),
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
            return number;
        return null;
    }

    private static string? ReadJsonString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }
}
