using System;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// Durable inbox for authenticated hospital webhooks. This version stores
// known and unknown dispute notifications; payment/refund routing is separate.
// Never interpret an inbox receipt as a completed financial operation.
public sealed class HospitalPaymentWebhookService
{
    private readonly AppDbContext _db;
    private readonly HospitalCashfreeGatewayService _gateway;
    private readonly ILogger<HospitalPaymentWebhookService> _logger;
    private readonly HospitalPaymentAllocationService _allocation;
    private readonly HospitalRefundReconciliationService? _refundReconciliation;

    public HospitalPaymentWebhookService(AppDbContext db,
        HospitalCashfreeGatewayService gateway,
        ILogger<HospitalPaymentWebhookService> logger,
        HospitalPaymentAllocationService allocation,
        HospitalRefundReconciliationService? refundReconciliation = null)
    {
        _db = db;
        _gateway = gateway;
        _logger = logger;
        _allocation = allocation;
        _refundReconciliation = refundReconciliation;
    }

    public sealed record WebhookResult(string Status, string Message,
        long? EventId = null, bool Persisted = false, bool Duplicate = false);

    private static bool ValidId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 150 &&
        System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[A-Za-z0-9_-]+\z");

    private static string? Text(JsonElement obj, string key)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var value))
            return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() :
            value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null;
    }

    private static decimal? ReadDecimal(JsonElement obj, string key)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var numeric))
            return numeric;
        if (value.ValueKind == JsonValueKind.String &&
            decimal.TryParse(value.GetString(),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var parsed))
            return parsed;
        return null;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // Only call after resolving a unique candidate hospital/dispute from the
    // incoming event. This method independently checks the original mapping
    // and signature before any database insert. It does not trust payload scope.
    public async Task<WebhookResult> ReceiveDisputeAsync(int hospitalId, string mode,
        string gatewayDisputeId, byte[] rawBody, string timestamp, string signature,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0 || !PaymentModePolicy.IsValidMode(mode) || !ValidId(gatewayDisputeId) ||
            rawBody == null || rawBody.Length is <= 0 or > 1048576 ||
            string.IsNullOrWhiteSpace(signature) || signature.Length > 512 ||
            string.IsNullOrWhiteSpace(timestamp) || timestamp.Length > 100)
            return new("Invalid", "Invalid webhook context.");

        // Permit delayed legitimate retries; deduplication is persistent.
        // Reject malformed and implausibly future timestamps.
        if (!CashfreeWebhookRequestReader.TryValidateWebhookTimestamp(timestamp))
            return new("Unauthorized", "Invalid webhook timestamp.");

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            if (!CashfreeWebhookRequestReader.TryReadEventType(root, out var eventType) ||
                eventType.Length > 100 ||
                !(eventType.StartsWith("DISPUTE_", StringComparison.Ordinal) ||
                  eventType.StartsWith("CHARGEBACK_", StringComparison.Ordinal)) ||
                !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return new("Invalid", "Unsupported dispute notification format.");
            var details = data.TryGetProperty("dispute", out var nested) &&
                nested.ValueKind == JsonValueKind.Object ? nested : data;
            var paymentHint = Text(details, "cf_payment_id");
            var orderHint = Text(details, "order_id");
            if (Text(details, "dispute_id") != gatewayDisputeId ||
                (paymentHint != null && !ValidId(paymentHint)) ||
                (orderHint != null && !ValidId(orderHint)))
                return new("ReviewRequired", "Dispute notification identity mismatch.");

            var candidates = await _db.HospitalPaymentDisputes.AsNoTracking().Where(x =>
                x.HospitalId == hospitalId && x.Provider == "Cashfree" && x.Mode == mode &&
                x.GatewayDisputeId == gatewayDisputeId).Take(2).ToListAsync(ct);
            if (candidates.Count > 1)
                return new("ReviewRequired", "Ambiguous original dispute mapping.");
            var d = candidates.SingleOrDefault();
            if (d != null && (d.CashfreeCredentialId is null or <= 0 ||
                (paymentHint != null && paymentHint != d.GatewayPaymentId)))
                return new("ReviewRequired", "Existing dispute identity mismatch.");
            if (d == null && !ValidId(paymentHint))
                return new("ReviewRequired", "Unknown dispute requires original payment ID.");

            var paymentQuery = _db.HospitalPaymentTransactions.AsNoTracking().Where(x =>
                x.HospitalId == hospitalId && x.Mode == mode && x.Status == "Captured" &&
                x.PaymentSource == "Order" && x.HospitalPaymentQrId == null &&
                x.HospitalPaymentOrderId != null);
            if (d != null)
                paymentQuery = paymentQuery.Where(x => x.Id == d.HospitalPaymentTransactionId &&
                    x.GatewayPaymentId == d.GatewayPaymentId);
            else
                paymentQuery = paymentQuery.Where(x => x.GatewayPaymentId == paymentHint);
            var payments = await paymentQuery.Take(2).ToListAsync(ct);
            if (payments.Count != 1)
                return new("ReviewRequired", "Unique original captured payment required.");
            var payment = payments[0];
            var order = await _db.HospitalPaymentOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == payment.HospitalPaymentOrderId && x.HospitalId == hospitalId, ct);
            if (order == null || order.CashfreeCredentialId is null or <= 0 || order.Mode != mode ||
                order.Status != "Captured" || order.BillingId != payment.BillingId ||
                order.Amount != payment.Amount || order.Amount <= 0m || order.Currency != "INR" ||
                order.GatewayOrderId != payment.GatewayOrderId || order.GatewayPaymentId != payment.GatewayPaymentId ||
                !ValidId(order.GatewayOrderId) || !ValidId(payment.GatewayPaymentId) ||
                (orderHint != null && orderHint != order.GatewayOrderId) ||
                (d != null && (d.CashfreeCredentialId != order.CashfreeCredentialId ||
                    (d.GatewayOrderId != null && d.GatewayOrderId != order.GatewayOrderId))))
                return new("ReviewRequired", "Original merchant/order mapping mismatch.");
            var credentialId = order.CashfreeCredentialId.Value;
            if (!await _gateway.VerifyWebhookSignatureAsync(hospitalId, mode, rawBody,
                    timestamp, signature, credentialId, ct))
                return new("Unauthorized", "Invalid webhook signature.");

            var bill = await _db.Billings.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == payment.BillingId && x.HospitalId == hospitalId, ct);
            var ledger = await _db.BillingPaymentTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == payment.BillingPaymentTransactionId && x.HospitalId == hospitalId &&
                x.BillingId == payment.BillingId, ct);
            if (bill == null || bill.BranchId != order.BranchId || bill.PatientId != order.PatientId ||
                ledger == null || ledger.PaymentMethod != "Cashfree" || ledger.Status != "Paid" ||
                ledger.Amount != payment.Amount || ledger.BranchId != order.BranchId ||
                ledger.ReferenceNumber != payment.GatewayPaymentId)
                return new("ReviewRequired", "Original billing ledger mismatch.");

            // Store only a minimal replayable reconciliation trigger, not raw
            // patient information, signatures, credentials or evidence documents.
            var sanitized = JsonSerializer.Serialize(new
            {
                type = eventType,
                dispute_id = gatewayDisputeId,
                cf_payment_id = payment.GatewayPaymentId,
                order_id = order.GatewayOrderId
            });
            return await PersistAsync(new HospitalPaymentWebhookEvent
            {
                HospitalId = hospitalId,
                BranchId = order.BranchId,
                BillingId = order.BillingId,
                Provider = "Cashfree",
                Mode = mode,
                CashfreeCredentialId = credentialId,
                EventType = eventType,
                EventCategory = HospitalPaymentWebhookEvent.CategoryDispute,
                GatewayDisputeId = gatewayDisputeId,
                GatewayOrderId = order.GatewayOrderId,
                GatewayPaymentId = payment.GatewayPaymentId,
                HospitalPaymentDisputeId = d?.Id,
                HospitalPaymentTransactionId = payment.Id,
                HospitalPaymentOrderId = order.Id,
                SignatureVerified = true,
                SignatureVerifiedAtUtc = DateTime.UtcNow,
                WebhookTimestamp = timestamp,
                PayloadJson = sanitized,
                PayloadSanitized = true,
                PayloadHash = Hash(rawBody),
                // Until a verified outcome processor exists, keep this event
                // visible for manual review and never retry financial mutations.
                ProcessingStatus = HospitalPaymentWebhookEvent.StatusReconciliationPending,
                RetryDisabled = true,
                RequiresManualReview = true,
                ReconciliationNotes = d == null
                    ? "Authenticated unknown dispute stored; gateway discovery required."
                    : "Authenticated notification stored; verified dispute outcome pending."
            }, ct);
        }
        catch (JsonException) { return new("Invalid", "Malformed webhook JSON."); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning("Webhook receipt failed. Hospital={HospitalId}, ErrorType={ErrorType}",
                hospitalId, ex.GetType().Name);
            return new("Unavailable", "Webhook storage could not be confirmed; retry the same notification.");
        }
    }

    // Route appointment-owned success notifications here after resolving the
    // original order. The signature is checked again against its pinned merchant.
    // The shared allocator remains the only writer of real billing credits.
    public async Task<WebhookResult> ReceiveAppointmentPaymentAsync(
        int hospitalId, string mode, string gatewayOrderId, byte[] rawBody,
        string timestamp, string signature, CancellationToken ct = default)
    {
        if (hospitalId <= 0 || !PaymentModePolicy.IsValidMode(mode) || !ValidId(gatewayOrderId) ||
            rawBody == null || rawBody.Length is <= 0 or > 1048576 ||
            string.IsNullOrWhiteSpace(signature) || signature.Length > 512 ||
            string.IsNullOrWhiteSpace(timestamp) || timestamp.Length > 100)
            return new("Invalid", "Invalid appointment webhook context.");
        if (!CashfreeWebhookRequestReader.TryValidateWebhookTimestamp(timestamp))
            return new("Unauthorized", "Invalid webhook timestamp.");

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            if (!CashfreeWebhookRequestReader.TryReadEventType(root, out var appointmentEventType) ||
                appointmentEventType != "PAYMENT_SUCCESS_WEBHOOK" ||
                !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("order", out var orderData) ||
                Text(orderData, "order_id") != gatewayOrderId ||
                !data.TryGetProperty("payment", out var payment) ||
                Text(payment, "payment_status") != "SUCCESS")
                return new("Invalid", "Unsupported appointment payment notification.");
            var paymentId = Text(payment, "cf_payment_id");
            if (!ValidId(paymentId)) return new("Invalid", "Invalid payment identity.");

            var orders = await _db.HospitalPaymentOrders.AsNoTracking().Where(x =>
                x.HospitalId == hospitalId && x.Mode == mode && x.GatewayOrderId == gatewayOrderId &&
                x.CashfreeCredentialId > 0).Take(2).ToListAsync(ct);
            if (orders.Count != 1) return new("ReviewRequired", "Unique original order required.");
            var order = orders[0];
            var credentialId = order.CashfreeCredentialId!.Value;
            if (!await _gateway.VerifyWebhookSignatureAsync(hospitalId, mode, rawBody,
                    timestamp, signature, credentialId, ct))
                return new("Unauthorized", "Invalid webhook signature.");

            var attempts = await _db.PatientAppointmentPayments.AsNoTracking().Where(x =>
                x.HospitalLocalOrderId == order.LocalOrderId).Take(2).ToListAsync(ct);
            if (attempts.Count != 1) return new("ReviewRequired", "Unique appointment payment attempt required.");
            var attempt = attempts[0];
            if (!attempt.HasPinnedContext || attempt.HospitalId != hospitalId ||
                attempt.PatientId != order.PatientId || attempt.BranchId != order.BranchId ||
                attempt.BillingId != order.BillingId || attempt.Mode != mode ||
                attempt.CashfreeCredentialId != credentialId || attempt.Amount != order.Amount ||
                attempt.LocalOrderId != order.LocalOrderId || attempt.GatewayOrderId != gatewayOrderId ||
                order.Currency != "INR" || attempt.RequiresManualReview ||
                (attempt.GatewayPaymentId != null && attempt.GatewayPaymentId != paymentId) ||
                (order.GatewayPaymentId != null && order.GatewayPaymentId != paymentId) ||
                await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == order.Id, ct))
                return new("ReviewRequired", "Appointment order identity mismatch.");

            // Persist a sanitized trigger before external reconciliation. A receipt
            // alone is never treated as evidence of capture or allocation.
            var receipt = await PersistAsync(new HospitalPaymentWebhookEvent
            {
                HospitalId = hospitalId,
                BranchId = order.BranchId,
                BillingId = order.BillingId,
                Provider = "Cashfree",
                Mode = mode,
                CashfreeCredentialId = credentialId,
                EventType = "PAYMENT_SUCCESS_WEBHOOK",
                EventCategory = HospitalPaymentWebhookEvent.CategoryPayment,
                GatewayOrderId = gatewayOrderId,
                GatewayPaymentId = paymentId,
                HospitalPaymentOrderId = order.Id,
                Amount = order.Amount,
                Currency = "INR",
                SignatureVerified = true,
                SignatureVerifiedAtUtc = DateTime.UtcNow,
                WebhookTimestamp = timestamp,
                PayloadHash = Hash(rawBody),
                PayloadSanitized = true,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    type = "PAYMENT_SUCCESS_WEBHOOK",
                    order_id = gatewayOrderId,
                    cf_payment_id = paymentId
                }),
                ProcessingStatus = HospitalPaymentWebhookEvent.StatusReconciliationPending,
                RetryDisabled = true,
                RequiresManualReview = true,
                ReconciliationNotes = "Authenticated appointment payment; allocation not yet confirmed."
            }, ct);
            if (!receipt.Persisted || !receipt.EventId.HasValue) return receipt;

            // Both modes use the same independently verified allocation pipeline.
            // The injected allocator enforces the configured financial database
            // isolation before any ledger write. Test is never real money.
            var payments = await _gateway.FetchOrderPaymentsAsync(hospitalId, mode, gatewayOrderId, credentialId, ct);
            if (payments.ValueKind != JsonValueKind.Array)
                return new("StoredPendingReview", "Unexpected gateway payment evidence.", receipt.EventId, true, receipt.Duplicate);
            var successful = payments.EnumerateArray().Where(x => Text(x, "payment_status") == "SUCCESS").Take(2).ToList();
            if (successful.Count != 1 || Text(successful[0], "cf_payment_id") != paymentId ||
                Text(successful[0], "payment_currency") != "INR" ||
                !successful[0].TryGetProperty("payment_amount", out var amount) ||
                amount.ValueKind != JsonValueKind.Number || !amount.TryGetDecimal(out var value) || value != order.Amount)
                return new("StoredPendingReview", "Gateway payment evidence requires reconciliation.", receipt.EventId, true, receipt.Duplicate);

            if (!await _allocation.AllocateOrderAsync(hospitalId, order.Id, paymentId!, ct))
                return new("StoredPendingReview", "Payment allocation not confirmed.", receipt.EventId, true, receipt.Duplicate);
            var now = DateTime.UtcNow;
            var updated = await _db.HospitalPaymentWebhookEvents.Where(x => x.Id == receipt.EventId.Value &&
                x.HospitalId == hospitalId && x.CashfreeCredentialId == credentialId && x.Mode == mode &&
                x.Provider == "Cashfree" && x.SignatureVerified &&
                x.EventCategory == HospitalPaymentWebhookEvent.CategoryPayment &&
                x.HospitalPaymentOrderId == order.Id && x.GatewayOrderId == gatewayOrderId &&
                x.GatewayPaymentId == paymentId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProcessingStatus, HospitalPaymentWebhookEvent.StatusProcessed)
                    .SetProperty(x => x.ProcessedAt, x => x.ProcessedAt ?? (DateTime?)now)
                    .SetProperty(x => x.UpdatedAtUtc, now)
                    .SetProperty(x => x.RequiresManualReview, false)
                    .SetProperty(x => x.ReconciliationNotes, mode == "Test"
                        ? "Sandbox allocation confirmed in isolated test database; no real money collected."
                        : "Shared allocator confirmed payment allocation."), ct);
            return updated == 1
                ? new("Processed", mode == "Test" ? "Verified sandbox appointment payment allocated; no real money collected." : "Verified appointment payment allocated.", receipt.EventId, true, receipt.Duplicate)
                : new("Unavailable", "Allocation completed; inbox update not confirmed. Retry safely.", receipt.EventId, true, receipt.Duplicate);
        }
        catch (JsonException) { return new("Invalid", "Malformed webhook JSON."); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning("Appointment webhook processing failed. Hospital={HospitalId}, ErrorType={ErrorType}", hospitalId, ex.GetType().Name);
            return new("Unavailable", "Payment processing could not be confirmed; retry the same notification.");
        }
    }

    public async Task<WebhookResult> RecordOrderOrLinkEventAsync(
        int hospitalId,
        int? branchId,
        int? billingId,
        string mode,
        int credentialId,
        string eventType,
        string eventCategory,
        string? gatewayOrderId,
        string? gatewayPaymentId,
        string? gatewayLinkId,
        long? hospitalPaymentOrderId,
        long? hospitalPaymentLinkId,
        decimal? amount,
        byte[] rawBody,
        string timestamp,
        CancellationToken ct = default,
        long? refundId = null,
        string? gatewayRefundId = null,
        string? cfRefundId = null)
    {
        if (hospitalId <= 0 || credentialId <= 0 || !PaymentModePolicy.IsValidMode(mode) ||
            rawBody == null || rawBody.Length is <= 0 or > 1048576 ||
            string.IsNullOrWhiteSpace(eventType))
            return new("Invalid", "Invalid webhook metadata.");

        try
        {
            var sanitized = JsonSerializer.Serialize(new
            {
                type = eventType,
                order_id = gatewayOrderId,
                cf_payment_id = gatewayPaymentId,
                link_id = gatewayLinkId,
                refund_id = gatewayRefundId,
                mode
            });

            return await PersistAsync(new HospitalPaymentWebhookEvent
            {
                HospitalId = hospitalId,
                BranchId = branchId,
                BillingId = billingId,
                Provider = "Cashfree",
                Mode = mode,
                CashfreeCredentialId = credentialId,
                EventType = eventType.Length > 100 ? eventType[..100] : eventType,
                EventCategory = eventCategory,
                GatewayOrderId = gatewayOrderId,
                GatewayPaymentId = gatewayPaymentId,
                GatewayLinkId = gatewayLinkId,
                GatewayRefundId = gatewayRefundId,
                CfRefundId = cfRefundId,
                HospitalPaymentOrderId = hospitalPaymentOrderId,
                HospitalPaymentLinkId = hospitalPaymentLinkId,
                HospitalPaymentRefundId = refundId,
                Amount = amount,
                Currency = "INR",
                SignatureVerified = true,
                SignatureVerifiedAtUtc = DateTime.UtcNow,
                WebhookTimestamp = timestamp,
                PayloadHash = Hash(rawBody),
                PayloadSanitized = true,
                PayloadJson = sanitized,
                ProcessingStatus = eventType is "PAYMENT_FAILED_WEBHOOK" or "PAYMENT_USER_DROPPED_WEBHOOK"
                    ? HospitalPaymentWebhookEvent.StatusProcessed
                    : HospitalPaymentWebhookEvent.StatusReceived,
                ProcessedAt = eventType is "PAYMENT_FAILED_WEBHOOK" or "PAYMENT_USER_DROPPED_WEBHOOK"
                    ? DateTime.UtcNow
                    : null,
                RetryDisabled = true,
                ReconciliationNotes = $"Verified {mode} hospital webhook notification logged."
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning("Hospital webhook logging skipped. Hospital={HospitalId}, ErrorType={ErrorType}", hospitalId, ex.GetType().Name);
            return new("Unavailable", "Webhook logging unavailable.");
        }
    }

    public async Task MarkOrderOrLinkWebhookProcessedAsync(long? webhookEventId, CancellationToken ct = default)
    {
        if (!webhookEventId.HasValue || webhookEventId.Value <= 0)
            return;

        var now = DateTime.UtcNow;
        await _db.HospitalPaymentWebhookEvents
            .Where(x => x.Id == webhookEventId.Value && x.SignatureVerified)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.ProcessingStatus, HospitalPaymentWebhookEvent.StatusProcessed)
                .SetProperty(x => x.ProcessedAt, x => x.ProcessedAt ?? (DateTime?)now)
                .SetProperty(x => x.UpdatedAtUtc, now), ct);
    }

    // Shared inbox persistence. Only authenticated, server-resolved events may
    // reach this private method. Exact body deduplication is not financial
    // idempotency: changed representations can produce different hashes.
    private async Task<WebhookResult> PersistAsync(HospitalPaymentWebhookEvent row, CancellationToken ct)
    {
        var scope = FormattableString.Invariant($"Cashfree|{row.HospitalId}|{row.Mode}|{row.CashfreeCredentialId}|{row.EventCategory}|{row.PayloadHash}");
        row.DeduplicationKey = Hash(Encoding.UTF8.GetBytes(scope));
        row.EventId = "cf_" + row.DeduplicationKey;
        var now = DateTime.UtcNow;
        row.ReceivedAt = now;
        row.LastReceivedAtUtc = now;
        row.UpdatedAtUtc = now;

        // Final migration must enforce a unique filtered merchant/dedup index.
        // SERIALIZABLE prevents a check/insert race on SQL Server; deadlocks or
        // unique violations are not acknowledged as successful storage.
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var events = _db.Set<HospitalPaymentWebhookEvent>();
        var existing = await events.Where(x => x.Provider == "Cashfree" &&
            x.HospitalId == row.HospitalId && x.Mode == row.Mode &&
            x.CashfreeCredentialId == row.CashfreeCredentialId &&
            x.DeduplicationKey == row.DeduplicationKey).Take(2).ToListAsync(ct);
        if (existing.Count > 1)
            return new("ReviewRequired", "Duplicate inbox records require review.");
        if (existing.Count == 1)
        {
            var prior = existing[0];
            if (!prior.SignatureVerified || prior.PayloadHash != row.PayloadHash ||
                prior.EventType != row.EventType || prior.EventCategory != row.EventCategory ||
                prior.BranchId != row.BranchId || prior.BillingId != row.BillingId ||
                prior.Amount != row.Amount || prior.Currency != row.Currency || prior.GatewayDisputeId != row.GatewayDisputeId ||
                prior.HospitalPaymentTransactionId != row.HospitalPaymentTransactionId ||
                prior.HospitalPaymentOrderId != row.HospitalPaymentOrderId ||
                prior.GatewayPaymentId != row.GatewayPaymentId || prior.GatewayOrderId != row.GatewayOrderId ||
                (prior.HospitalPaymentDisputeId.HasValue && row.HospitalPaymentDisputeId.HasValue &&
                 prior.HospitalPaymentDisputeId != row.HospitalPaymentDisputeId))
                return new("ReviewRequired", "Stored event identity mismatch.");
            if (!prior.HospitalPaymentDisputeId.HasValue && row.HospitalPaymentDisputeId.HasValue)
                prior.HospitalPaymentDisputeId = row.HospitalPaymentDisputeId;
            if (prior.DuplicateDeliveryCount < int.MaxValue) prior.DuplicateDeliveryCount++;
            prior.LastDuplicateReceivedAtUtc = now;
            prior.LastReceivedAtUtc = now;
            prior.UpdatedAtUtc = now;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new("AlreadyStored", "Authenticated notification already stored; financial outcome not implied.", prior.Id, true, true);
        }
        events.Add(row);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new("StoredPendingReview", "Authenticated notification stored; financial outcome pending.", row.Id, true);
    }

    /// <summary>
    /// Processes a signature-verified hospital Cashfree webhook payload for either
    /// the legacy hospital route or the unified Cashfree webhook endpoint.
    /// </summary>
    public async Task<Microsoft.AspNetCore.Mvc.IActionResult> ProcessWebhookAsync(
        string mode,
        byte[] raw,
        string timestamp,
        string signature,
        HospitalPaymentLinkService linkService,
        CancellationToken ct = default)
    {
        if (mode is not ("Test" or "Live"))
            return new Microsoft.AspNetCore.Mvc.BadRequestResult();

        if (!_allocation.IsFinancialEnvironmentAllowed(mode))
        {
            return new Microsoft.AspNetCore.Mvc.ObjectResult(new
            {
                received = false,
                message = "Webhook mode does not match the configured financial environment."
            })
            {
                StatusCode = 503
            };
        }

        if (!CashfreeWebhookRequestReader.TryValidateWebhookTimestamp(timestamp) ||
            !CashfreeWebhookRequestReader.TryDecodeCanonicalSignature(signature, out _))
            return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (!CashfreeWebhookRequestReader.TryReadEventType(root, out var type))
                return new Microsoft.AspNetCore.Mvc.BadRequestResult();

            if (CashfreeWebhookRequestReader.IsSyntheticTestEvent(root, type))
            {
                if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                    return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                _logger.LogInformation(
                    "Acknowledged verified Cashfree dashboard test webhook on Hospital endpoint. Mode={Mode}, EventType={EventType}",
                    mode, type);
                return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                {
                    received = true,
                    ignored = true,
                    scope = "HospitalTestPing",
                    mode,
                    eventType = type,
                    message = "Verified Cashfree test webhook acknowledged."
                });
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return new Microsoft.AspNetCore.Mvc.BadRequestResult();

            if (type.StartsWith("DISPUTE_", StringComparison.Ordinal) ||
                type.StartsWith("CHARGEBACK_", StringComparison.Ordinal))
            {
                var disputeData = data.TryGetProperty("dispute", out var nested) &&
                    nested.ValueKind == JsonValueKind.Object ? nested : data;
                var disputeId = Text(disputeData, "dispute_id");
                var paymentHint = Text(disputeData, "cf_payment_id");
                var orderHint = Text(disputeData, "order_id");
                if (orderHint != null && !ValidId(orderHint))
                    return new Microsoft.AspNetCore.Mvc.BadRequestResult();

                if (!ValidId(disputeId))
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                }

                var matches = await _db.HospitalPaymentDisputes.AsNoTracking().Where(x =>
                    x.Provider == "Cashfree" && x.Mode == mode &&
                    x.GatewayDisputeId == disputeId).Take(2).ToListAsync(ct);
                if (matches.Count > 1)
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                }

                int candidateHospitalId = 0;
                if (matches.Count == 1)
                {
                    var dispute = matches[0];
                    if (dispute.CashfreeCredentialId is null or <= 0 ||
                        (paymentHint != null && paymentHint != dispute.GatewayPaymentId))
                    {
                        if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                            return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                        return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                    }
                    candidateHospitalId = dispute.HospitalId;
                }
                else if (ValidId(paymentHint))
                {
                    var candidates = await (
                        from capture in _db.HospitalPaymentTransactions.AsNoTracking()
                        join original in _db.HospitalPaymentOrders.AsNoTracking()
                            on capture.HospitalPaymentOrderId equals (long?)original.Id
                        where capture.Mode == mode && capture.Status == "Captured" &&
                            capture.PaymentSource == "Order" && capture.HospitalPaymentQrId == null &&
                            capture.GatewayPaymentId == paymentHint &&
                            original.HospitalId == capture.HospitalId && original.Mode == mode &&
                            original.Status == "Captured" && original.CashfreeCredentialId > 0 &&
                            original.GatewayPaymentId == capture.GatewayPaymentId &&
                            original.GatewayOrderId == capture.GatewayOrderId &&
                            (orderHint == null || original.GatewayOrderId == orderHint)
                        select capture.HospitalId).Take(2).ToListAsync(ct);
                    if (candidates.Count > 1)
                    {
                        if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                            return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                        return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                    }
                    if (candidates.Count == 1)
                        candidateHospitalId = candidates[0];
                }

                if (candidateHospitalId <= 0)
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                    _logger.LogInformation(
                        "Ignored verified dispute webhook with no matching hospital payment record. Mode={Mode}, EventType={EventType}",
                        mode, type);
                    return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                    {
                        received = true,
                        ignored = true,
                        scope = "UnmatchedOrOtherFlow",
                        mode,
                        eventType = type,
                        message = "Authenticated webhook did not match any hospital dispute or payment and was acknowledged safely."
                    });
                }

                var receipt = await ReceiveDisputeAsync(
                    candidateHospitalId, mode, disputeId!, raw, timestamp, signature, ct);
                if (receipt.Status == "Unauthorized") return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                if (receipt.Status == "Invalid") return new Microsoft.AspNetCore.Mvc.BadRequestResult();
                if (!receipt.Persisted || !receipt.EventId.HasValue ||
                    receipt.Status is not ("StoredPendingReview" or "AlreadyStored"))
                {
                    return new Microsoft.AspNetCore.Mvc.ObjectResult(new { received = false, status = receipt.Status })
                    {
                        StatusCode = 503
                    };
                }

                return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                {
                    received = true,
                    stored = true,
                    duplicate = receipt.Duplicate,
                    eventId = receipt.EventId,
                    status = receipt.Status,
                    financialProcessingConfirmed = false
                });
            }

            if (type == "PAYMENT_LINK_EVENT")
            {
                var linkPayload = data.TryGetProperty("payment_link", out var nestedLink) &&
                    nestedLink.ValueKind == JsonValueKind.Object ? nestedLink : data;
                var linkId = Text(linkPayload, "link_id") ?? Text(data, "link_id");
                if (!ValidId(linkId))
                    return new Microsoft.AspNetCore.Mvc.BadRequestResult();

                var links = await _db.HospitalPaymentLinks.AsNoTracking().Where(x =>
                    x.Provider == "Cashfree" && x.Mode == mode &&
                    x.GatewayLinkId == linkId && x.CashfreeCredentialId > 0).Take(2).ToListAsync(ct);
                if (links.Count == 0)
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                    _logger.LogInformation(
                        "Ignored verified PAYMENT_LINK_EVENT with no matching hospital payment link. Mode={Mode}",
                        mode);
                    return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                    {
                        received = true,
                        ignored = true,
                        scope = "Unmatched",
                        mode,
                        eventType = type,
                        message = "Authenticated payment link webhook did not match any hospital payment link and was acknowledged safely."
                    });
                }

                if (links.Count > 1)
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                }

                var link = links[0];
                if (!await _gateway.VerifyWebhookSignatureAsync(link.HospitalId, mode, raw,
                    timestamp, signature, link.CashfreeCredentialId!.Value, ct))
                    return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                var cfLinkId = Text(linkPayload, "cf_link_id") ?? Text(data, "cf_link_id");
                if (link.CfLinkId != null && cfLinkId != link.CfLinkId)
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);

                var linkStatus = Text(linkPayload, "link_status") ?? Text(data, "link_status");
                if (linkStatus is not ("PAID" or "EXPIRED" or "CANCELLED"))
                {
                    return new Microsoft.AspNetCore.Mvc.ObjectResult(new { received = false, status = "AwaitingReconciliation" })
                    {
                        StatusCode = 503
                    };
                }

                var linkEventLog = await RecordOrderOrLinkEventAsync(
                    link.HospitalId, link.BranchId, link.BillingId, mode, link.CashfreeCredentialId!.Value,
                    type, HospitalPaymentWebhookEvent.CategoryPaymentLink, link.GatewayOrderId,
                    link.GatewayPaymentId, link.GatewayLinkId, link.HospitalPaymentOrderId, link.Id,
                    link.Amount, raw, timestamp, ct);

                var linkResponse = await ReconcileLinkWebhookInternalAsync(link, linkService, ct);
                if (linkResponse is Microsoft.AspNetCore.Mvc.OkObjectResult)
                    await MarkOrderOrLinkWebhookProcessedAsync(linkEventLog.EventId, ct);
                return linkResponse;
            }

            if (type == "REFUND_STATUS_WEBHOOK")
            {
                if (!data.TryGetProperty("refund", out var refundData) || refundData.ValueKind != JsonValueKind.Object)
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                    return new Microsoft.AspNetCore.Mvc.BadRequestResult();
                }

                var refundId = Text(refundData, "refund_id");
                var refundOrderId = Text(refundData, "order_id");
                var refundPaymentId = Text(refundData, "cf_payment_id");
                if (!ValidId(refundId) ||
                    (refundOrderId != null && !ValidId(refundOrderId)) ||
                    (refundPaymentId != null && !ValidId(refundPaymentId)))
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                    return new Microsoft.AspNetCore.Mvc.BadRequestResult();
                }

                var refunds = await _db.HospitalPaymentRefunds.AsNoTracking()
                    .Where(x => x.Provider == "Cashfree" &&
                        x.Mode == mode &&
                        x.GatewayRefundId == refundId &&
                        x.CashfreeCredentialId > 0)
                    .Take(2)
                    .ToListAsync(ct);

                if (refunds.Count == 0)
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                    var isCmsRefund = await _db.CmsSubscriptionRefunds.AsNoTracking()
                        .AnyAsync(x => x.GatewayRefundId == refundId && x.Mode == mode, ct) ||
                        (!string.IsNullOrWhiteSpace(refundOrderId) &&
                         await _db.SubscriptionPurchases.AsNoTracking()
                            .AnyAsync(x => x.GatewayOrderId == refundOrderId && x.GatewayMode == mode, ct));

                    var scope = isCmsRefund ? "Cms" : "Unmatched";
                    _logger.LogInformation(
                        "Ignored verified refund webhook on Hospital endpoint without mutating records. Scope={Scope}, Mode={Mode}",
                        scope, mode);
                    return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                    {
                        received = true,
                        ignored = true,
                        scope,
                        mode,
                        eventType = type,
                        message = isCmsRefund
                            ? "Refund webhook belongs to CMS subscriptions and was acknowledged without modifying hospital or subscription records."
                            : "Authenticated refund webhook did not match any hospital refund and was acknowledged safely."
                    });
                }

                if (refunds.Count > 1)
                {
                    if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                        return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                }

                var refund = refunds[0];
                if (!await _gateway.VerifyWebhookSignatureAsync(refund.HospitalId, mode, raw,
                    timestamp, signature, refund.CashfreeCredentialId!.Value, ct))
                    return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                var refundCurrency = Text(refundData, "refund_currency");
                if (refundCurrency != null && !string.Equals(refundCurrency, refund.Currency ?? "INR", StringComparison.Ordinal))
                {
                    return new Microsoft.AspNetCore.Mvc.ConflictObjectResult(new
                    {
                        received = false,
                        status = "CurrencyMismatch",
                        message = "Refund currency does not match hospital refund record."
                    });
                }

                if ((refundOrderId != null && refund.GatewayOrderId != null && refundOrderId != refund.GatewayOrderId) ||
                    (refundPaymentId != null && refund.GatewayPaymentId != null && refundPaymentId != refund.GatewayPaymentId))
                {
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                }

                var webhookRefundAmount = ReadDecimal(refundData, "refund_amount");
                if (webhookRefundAmount.HasValue && webhookRefundAmount.Value != refund.Amount)
                {
                    return new Microsoft.AspNetCore.Mvc.ConflictObjectResult(new
                    {
                        received = false,
                        status = "AmountMismatch",
                        message = "Refund amount does not match hospital refund record."
                    });
                }

                var refundLog = await RecordOrderOrLinkEventAsync(
                    refund.HospitalId, null, refund.BillingId, mode, refund.CashfreeCredentialId!.Value,
                    type, HospitalPaymentWebhookEvent.CategoryRefund, refund.GatewayOrderId,
                    refund.GatewayPaymentId, null, null, null,
                    refund.Amount, raw, timestamp, ct,
                    refundId: refund.Id,
                    gatewayRefundId: refund.GatewayRefundId,
                    cfRefundId: refund.CfRefundId);

                if (_refundReconciliation == null)
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);

                var reconciled = await _refundReconciliation.ReconcileAsync(refund.HospitalId, refund.Id, ct);
                if (reconciled.Outcome == "Reconciled")
                {
                    await MarkOrderOrLinkWebhookProcessedAsync(refundLog.EventId, ct);
                    return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                    {
                        received = true,
                        mode,
                        duplicate = refundLog.Duplicate,
                        eventId = refundLog.EventId,
                        refundId = refund.Id,
                        status = reconciled.Outcome,
                        isSandbox = mode == "Test",
                        financialProcessingConfirmed = true,
                        message = reconciled.Message
                    });
                }

                if (reconciled.Outcome == "ReviewRequired")
                {
                    return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                    {
                        received = true,
                        mode,
                        duplicate = refundLog.Duplicate,
                        eventId = refundLog.EventId,
                        refundId = refund.Id,
                        status = reconciled.Outcome,
                        isSandbox = mode == "Test",
                        financialProcessingConfirmed = false,
                        message = reconciled.Message
                    });
                }

                return new Microsoft.AspNetCore.Mvc.ObjectResult(new
                {
                    received = false,
                    eventId = refundLog.EventId,
                    refundId = refund.Id,
                    status = reconciled.Outcome,
                    message = reconciled.Message
                })
                {
                    StatusCode = 503
                };
            }

            if (!data.TryGetProperty("order", out var orderData) || orderData.ValueKind != JsonValueKind.Object)
            {
                if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                    return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                {
                    received = true,
                    ignored = true,
                    scope = "Unmatched",
                    mode,
                    eventType = type,
                    message = "Authenticated webhook without hospital order context acknowledged safely."
                });
            }

            var gatewayOrderId = Text(orderData, "order_id");
            if (!ValidId(gatewayOrderId))
            {
                if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                    return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                return new Microsoft.AspNetCore.Mvc.BadRequestResult();
            }

            var orders = await _db.HospitalPaymentOrders.AsNoTracking().Where(x =>
                x.GatewayOrderId == gatewayOrderId && x.Mode == mode && x.CashfreeCredentialId > 0).Take(2).ToListAsync(ct);
            if (orders.Count == 0)
            {
                if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                    return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

                var isCmsOrder = await _db.SubscriptionPurchases.AsNoTracking()
                    .AnyAsync(x => x.GatewayOrderId == gatewayOrderId && x.GatewayMode == mode, ct);
                var scope = isCmsOrder ? "Cms" : "Unmatched";
                _logger.LogInformation(
                    "Ignored verified webhook on Hospital endpoint without mutating records. Scope={Scope}, Mode={Mode}, EventType={EventType}",
                    scope, mode, type);
                return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                {
                    received = true,
                    ignored = true,
                    scope,
                    mode,
                    eventType = type,
                    message = isCmsOrder
                        ? "Webhook belongs to CMS subscriptions and was acknowledged without modifying hospital or subscription records."
                        : "Authenticated webhook did not match any hospital order and was acknowledged safely."
                });
            }

            if (orders.Count > 1)
            {
                if (!await _gateway.VerifyWebhookSignatureForModeAsync(mode, raw, timestamp, signature, ct))
                    return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
            }

            var order = orders[0];
            if (!await _gateway.VerifyWebhookSignatureAsync(order.HospitalId, mode, raw,
                timestamp, signature, order.CashfreeCredentialId!.Value, ct))
                return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();

            if (type is "PAYMENT_FAILED_WEBHOOK" or "PAYMENT_USER_DROPPED_WEBHOOK")
            {
                var failedLog = await RecordOrderOrLinkEventAsync(
                    order.HospitalId, order.BranchId, order.BillingId, mode, order.CashfreeCredentialId!.Value,
                    type, HospitalPaymentWebhookEvent.CategoryPayment, gatewayOrderId, null, null,
                    order.Id, null, order.Amount, raw, timestamp, ct);
                await MarkOrderOrLinkWebhookProcessedAsync(failedLog.EventId, ct);
                return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                {
                    received = true,
                    mode,
                    duplicate = failedLog.Duplicate,
                    eventId = failedLog.EventId,
                    eventType = type
                });
            }

            if (type != "PAYMENT_SUCCESS_WEBHOOK")
            {
                _logger.LogInformation(
                    "Ignored authenticated unsupported event type on Hospital endpoint. Mode={Mode}, EventType={EventType}",
                    mode, type);
                return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                {
                    received = true,
                    ignored = true,
                    scope = "UnsupportedEventType",
                    mode,
                    eventType = type
                });
            }

            var orderCurrency = Text(orderData, "order_currency");
            if (orderCurrency != null && !string.Equals(orderCurrency, order.Currency, StringComparison.Ordinal))
            {
                return new Microsoft.AspNetCore.Mvc.ConflictObjectResult(new
                {
                    received = false,
                    status = "CurrencyMismatch",
                    message = "Webhook order currency does not match hospital order."
                });
            }

            var orderAmount = ReadDecimal(orderData, "order_amount");
            if (orderAmount.HasValue && orderAmount.Value != order.Amount)
            {
                return new Microsoft.AspNetCore.Mvc.ConflictObjectResult(new
                {
                    received = false,
                    status = "AmountMismatch",
                    message = "Webhook order amount does not match hospital order."
                });
            }

            if (!data.TryGetProperty("payment", out var payment))
                return new Microsoft.AspNetCore.Mvc.BadRequestResult();

            var paymentId = Text(payment, "cf_payment_id");
            if (!ValidId(paymentId) || Text(payment, "payment_status") != "SUCCESS")
                return new Microsoft.AspNetCore.Mvc.BadRequestResult();

            var paymentAmount = ReadDecimal(payment, "payment_amount");
            if (paymentAmount.HasValue && paymentAmount.Value != order.Amount)
            {
                return new Microsoft.AspNetCore.Mvc.ConflictObjectResult(new
                {
                    received = false,
                    status = "AmountMismatch",
                    message = "Webhook payment amount does not match hospital order."
                });
            }

            var mappedLinks = await _db.HospitalPaymentLinks.AsNoTracking().Where(x =>
                x.HospitalPaymentOrderId == order.Id).Take(2).ToListAsync(ct);
            if (mappedLinks.Count > 0)
            {
                if (order.IdempotencyKey?.StartsWith("appt:", StringComparison.OrdinalIgnoreCase) == true ||
                    await _db.PatientAppointmentPayments.AsNoTracking()
                        .AnyAsync(x => x.HospitalLocalOrderId == order.LocalOrderId, ct))
                {
                    return new Microsoft.AspNetCore.Mvc.ObjectResult(new { received = false, status = "ReviewRequired" })
                    {
                        StatusCode = 503
                    };
                }
                if (mappedLinks.Count != 1)
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
                var link = mappedLinks[0];
                if (link.Provider != "Cashfree" || link.HospitalId != order.HospitalId ||
                    link.Mode != mode || link.CashfreeCredentialId != order.CashfreeCredentialId ||
                    link.BillingId != order.BillingId || link.GatewayOrderId != order.GatewayOrderId ||
                    link.GatewayPaymentId != paymentId || link.Amount != order.Amount)
                    return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);

                return await ReconcileLinkWebhookInternalAsync(link, linkService, ct);
            }

            var appointmentOwned = await _db.PatientAppointmentPayments.AsNoTracking()
                .AnyAsync(x => x.HospitalLocalOrderId == order.LocalOrderId, ct);
            if (appointmentOwned || order.IdempotencyKey?.StartsWith("appt:", StringComparison.OrdinalIgnoreCase) == true)
            {
                var receipt = await ReceiveAppointmentPaymentAsync(
                    order.HospitalId, mode, gatewayOrderId!, raw, timestamp, signature, ct);
                if (receipt.Status == "Unauthorized") return new Microsoft.AspNetCore.Mvc.UnauthorizedResult();
                if (receipt.Status == "Invalid") return new Microsoft.AspNetCore.Mvc.BadRequestResult();
                if (!receipt.Persisted || !receipt.EventId.HasValue)
                {
                    return new Microsoft.AspNetCore.Mvc.ObjectResult(new { received = false, status = receipt.Status })
                    {
                        StatusCode = 503
                    };
                }

                var currentOrder = await _db.HospitalPaymentOrders.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == order.Id && x.HospitalId == order.HospitalId, ct);
                if (receipt.Status == "Processed" && currentOrder != null &&
                    currentOrder.Mode == mode && currentOrder.GatewayPaymentId == paymentId &&
                    await _allocation.HasExactOrderAllocationAsync(currentOrder, ct))
                {
                    return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                    {
                        received = true,
                        stored = true,
                        eventId = receipt.EventId,
                        duplicate = receipt.Duplicate,
                        status = receipt.Status,
                        mode,
                        isSandbox = mode == "Test",
                        financialProcessingConfirmed = true,
                        realPaymentConfirmed = mode == "Live"
                    });
                }

                return new Microsoft.AspNetCore.Mvc.ObjectResult(new
                {
                    received = false,
                    stored = true,
                    eventId = receipt.EventId,
                    status = receipt.Status,
                    financialProcessingConfirmed = false
                })
                {
                    StatusCode = 503
                };
            }

            var orderEventLog = await RecordOrderOrLinkEventAsync(
                order.HospitalId, order.BranchId, order.BillingId, mode, order.CashfreeCredentialId!.Value,
                type, HospitalPaymentWebhookEvent.CategoryPayment, gatewayOrderId, paymentId, null,
                order.Id, null, order.Amount, raw, timestamp, ct);

            var allocation = await _allocation.VerifyAndAllocateOrderAsync(order, paymentId, ct);
            if (allocation.StatusCode == 200)
            {
                await MarkOrderOrLinkWebhookProcessedAsync(orderEventLog.EventId, ct);
                return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                {
                    received = true,
                    mode,
                    duplicate = orderEventLog.Duplicate,
                    eventId = orderEventLog.EventId,
                    isSandbox = mode == "Test",
                    financialProcessingConfirmed = true,
                    realPaymentConfirmed = mode == "Live"
                });
            }

            return new Microsoft.AspNetCore.Mvc.ObjectResult(new { received = false, status = "ReviewRequired" })
            {
                StatusCode = 503
            };
        }
        catch (JsonException)
        {
            return new Microsoft.AspNetCore.Mvc.BadRequestResult();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cashfree hospital webhook processing failed. Mode={Mode}", mode);
            return new Microsoft.AspNetCore.Mvc.StatusCodeResult(503);
        }
    }

    private static async Task<Microsoft.AspNetCore.Mvc.IActionResult> ReconcileLinkWebhookInternalAsync(
        HospitalPaymentLink link,
        HospitalPaymentLinkService service,
        CancellationToken ct)
    {
        var result = await service.ReconcileAsync(link.HospitalId, link.Id, ct);
        if (result is Microsoft.AspNetCore.Mvc.OkObjectResult ok && ok.Value != null)
        {
            var body = JsonSerializer.SerializeToElement(ok.Value);
            if (body.ValueKind == JsonValueKind.Object)
            {
                var isConfirmed = body.TryGetProperty("paymentConfirmed", out var confirmed) &&
                    confirmed.ValueKind == JsonValueKind.True;
                var isReleased = body.TryGetProperty("reservationReleased", out var released) &&
                    released.ValueKind == JsonValueKind.True;
                if (isConfirmed || isReleased)
                {
                    return new Microsoft.AspNetCore.Mvc.OkObjectResult(new
                    {
                        received = true,
                        mode = link.Mode,
                        isSandbox = link.Mode == "Test",
                        financialProcessingConfirmed = isConfirmed,
                        reservationReleased = isReleased,
                        realPaymentConfirmed = isConfirmed && link.Mode == "Live"
                    });
                }
            }
        }
        return new Microsoft.AspNetCore.Mvc.ObjectResult(new { received = false, status = "ReviewRequired" })
        {
            StatusCode = 503
        };
    }
}
