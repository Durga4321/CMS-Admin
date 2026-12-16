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

    public HospitalPaymentWebhookService(AppDbContext db,
        HospitalCashfreeGatewayService gateway,
        ILogger<HospitalPaymentWebhookService> logger,
        HospitalPaymentAllocationService allocation)
    {
        _db = db;
        _gateway = gateway;
        _logger = logger;
        _allocation = allocation;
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
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds) ||
            milliseconds <= 0 || milliseconds > DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds())
            return new("Unauthorized", "Invalid webhook timestamp.");

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var eventType = Text(root, "type");
            if (eventType == null || eventType.Length > 100 ||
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
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) ||
            ms <= 0 || ms > DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds())
            return new("Unauthorized", "Invalid webhook timestamp.");

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            if (Text(root, "type") != "PAYMENT_SUCCESS_WEBHOOK" ||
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
        CancellationToken ct = default)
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
                HospitalPaymentOrderId = hospitalPaymentOrderId,
                HospitalPaymentLinkId = hospitalPaymentLinkId,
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
}
