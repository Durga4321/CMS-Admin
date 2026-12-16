using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Data;
using System.Text.Json;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Services;

/// <summary>
/// Read-only gateway reconciliation for order-backed hospital refunds.
/// Never creates a new refund at Cashfree.
/// Invoke from an authorized hospital-admin endpoint or a controlled job.
/// </summary>
public sealed class HospitalRefundReconciliationService
{
    private readonly AppDbContext _db;
    private readonly HospitalCashfreeGatewayService _gateway;

    private readonly IConfiguration? _configuration;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IHostEnvironment? _environment;

    public HospitalRefundReconciliationService(AppDbContext db, HospitalCashfreeGatewayService gateway,
        IConfiguration? configuration = null, IServiceScopeFactory? scopeFactory = null,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _environment = environment;
    }

    public sealed record Result(long RefundId, string Outcome, string Message, string? GatewayRefundId = null);

    public async Task<Result> ReconcileAsync(int hospitalId, long refundId, CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0 || refundId <= 0)
            return new Result(refundId, "Invalid", "Valid hospital and refund IDs are required.");

        var refund = await _db.HospitalPaymentRefunds.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == refundId && x.HospitalId == hospitalId, cancellationToken);
        if (refund == null)
            return new Result(refundId, "NotFound", "Hospital refund not found.");

        var payment = await _db.HospitalPaymentTransactions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == refund.HospitalPaymentTransactionId && x.HospitalId == hospitalId, cancellationToken);
        if (payment == null || payment.BillingId != refund.BillingId)
            return new Result(refundId, "ReviewRequired", "Refund transaction or billing identity is inconsistent.");

        if (payment.Status != "Captured" || string.IsNullOrWhiteSpace(payment.GatewayPaymentId)
            || payment.Mode is not ("Test" or "Live"))
            return new Result(refundId, "ReviewRequired", "Original payment is not a valid captured Cashfree payment.");

        if (!IsFinancialEnvironmentAllowed(_db, payment.Mode) || refund.Provider != "Cashfree" ||
            refund.Mode != payment.Mode || refund.Currency != "INR" ||
            refund.GatewayOrderId != payment.GatewayOrderId || refund.GatewayPaymentId != payment.GatewayPaymentId ||
            payment.Amount <= 0m || decimal.Round(payment.Amount, 2) != payment.Amount)
            return new(refundId, "ReviewRequired", "Refund identity or financial database environment is invalid.");

        // Cashfree refunds are order-scoped. Never guess a merchant or refund ID.
        if (payment.PaymentSource != "Order" || !payment.HospitalPaymentOrderId.HasValue
            || payment.HospitalPaymentQrId.HasValue || string.IsNullOrWhiteSpace(payment.GatewayOrderId))
            return new Result(refundId, "ReviewRequired", "Cashfree order mapping is required; QR migration is pending.");

        var order = await _db.HospitalPaymentOrders.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == payment.HospitalPaymentOrderId.Value
                && x.HospitalId == hospitalId && x.Mode == payment.Mode, cancellationToken);
        if (order == null || order.BillingId != payment.BillingId
            || order.GatewayPaymentId != payment.GatewayPaymentId
            || order.GatewayOrderId != payment.GatewayOrderId
            || order.Currency != "INR" || order.Amount != payment.Amount || order.Status != "Captured"
            || order.CashfreeCredentialId is null or <= 0 || refund.CashfreeCredentialId != order.CashfreeCredentialId)
            return new Result(refundId, "ReviewRequired", "Original Cashfree order or credential identity is inconsistent.");

        if (refund.Amount <= 0 || refund.Amount > payment.Amount || decimal.Round(refund.Amount, 2) != refund.Amount
            || string.IsNullOrWhiteSpace(refund.GatewayRefundId)
            || refund.GatewayRefundId.Length > 150 || refund.GatewayRefundId != refund.GatewayRefundId.Trim()
            || refund.GatewayRefundId.StartsWith("REQUESTED-", StringComparison.OrdinalIgnoreCase))
            return new Result(refundId, "ReviewRequired", "A valid amount and durable Cashfree merchant refund ID are required. Do not match by amount alone.");

        var credential = await _db.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == order.CashfreeCredentialId.Value,
                cancellationToken);
        if (credential == null || !credential.IsVerified || !credential.HasStoredCredentials() ||
            !credential.MatchesHistoricalPayment(AuthDemo.Models.CashfreeMerchantCredential.MerchantTypeHospital,
                hospitalId, payment.Mode))
            return new Result(refundId, "ReviewRequired", "Original hospital Cashfree credential is invalid.");

        string status;
        string? cfRefundId;
        string? gatewayStatus;
        try
        {
            var original = await _gateway.FetchPaymentAsync(hospitalId, payment.Mode,
                order.GatewayOrderId!, payment.GatewayPaymentId!, order.CashfreeCredentialId.Value, cancellationToken);
            if (!original.Captured || original.Currency != "INR" || original.Amount != payment.Amount)
                return new Result(refundId, "ReviewRequired", "Original gateway payment does not match.");

            var remote = await _gateway.FetchRefundAsync(hospitalId, payment.Mode,
                order.GatewayOrderId!, refund.GatewayRefundId, order.CashfreeCredentialId.Value, cancellationToken);
            if (ReadId(remote, "refund_id") != refund.GatewayRefundId
                || ReadId(remote, "order_id") != order.GatewayOrderId
                || ReadId(remote, "cf_payment_id") != payment.GatewayPaymentId
                || !remote.TryGetProperty("refund_amount", out var amount)
                || !amount.TryGetDecimal(out var value) || value != refund.Amount
                || (remote.TryGetProperty("refund_currency", out var currency)
                    && (currency.ValueKind != JsonValueKind.String || currency.GetString() != "INR")))
                return new Result(refundId, "ReviewRequired", "Gateway refund identity, currency or amount does not match.");

            cfRefundId = ReadId(remote, "cf_refund_id");
            if (string.IsNullOrWhiteSpace(cfRefundId) || cfRefundId.Length > 150 ||
                cfRefundId != cfRefundId.Trim() ||
                (!string.IsNullOrEmpty(refund.CfRefundId) && refund.CfRefundId != cfRefundId))
                return new(refundId, "ReviewRequired", "Cashfree-generated refund identity is inconsistent.");
            gatewayStatus = ReadId(remote, "refund_status");
            status = gatewayStatus switch
            {
                "SUCCESS" => "processed",
                "PENDING" => "pending",
                "FAILED" => "failed",
                _ => "unknown"
            };
            if (status == "unknown")
                return new Result(refundId, "ReviewRequired", "Unrecognized Cashfree refund status.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new Result(refundId, "GatewayUnavailable", "Gateway lookup failed. No refund was issued or changed.");
        }

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        // Lock order, invoice, payment and refund in that order. All financial
        // writers must use compatible locking rules to avoid concurrent allocations.
        var lockedOrder = (await _db.HospitalPaymentOrders.FromSqlInterpolated(
            $"SELECT * FROM HospitalPaymentOrders WHERE Id = {order.Id} AND HospitalId = {hospitalId} FOR UPDATE")
            .AsNoTracking().ToListAsync(cancellationToken))
            .SingleOrDefault();
        if (!IsFinancialEnvironmentAllowed(_db, payment.Mode) || lockedOrder == null || lockedOrder.CashfreeCredentialId != order.CashfreeCredentialId ||
            lockedOrder.GatewayOrderId != order.GatewayOrderId || lockedOrder.GatewayPaymentId != payment.GatewayPaymentId ||
            lockedOrder.BillingId != payment.BillingId || lockedOrder.Amount != payment.Amount ||
            lockedOrder.BranchId != order.BranchId || lockedOrder.PatientId != order.PatientId ||
            lockedOrder.Mode != payment.Mode || lockedOrder.Currency != "INR" || lockedOrder.Status != "Captured")
            return new Result(refundId, "ReviewRequired", "Original order changed during gateway lookup.");

        var bill = (await _db.Billings.FromSqlInterpolated(
            $"SELECT * FROM Billings WHERE Id = {payment.BillingId} AND HospitalId = {hospitalId} FOR UPDATE")
            .ToListAsync(cancellationToken))
            .SingleOrDefault();
        if (bill == null)
            return new Result(refundId, "ReviewRequired", "Original invoice is missing.");
        await _db.Entry(bill).ReloadAsync(cancellationToken);
        if (bill.PatientId != lockedOrder.PatientId || bill.TotalAmount < 0m)
            return new(refundId, "ReviewRequired", "Original invoice identity is inconsistent.");
        var freshCredential = await _db.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == order.CashfreeCredentialId.Value, cancellationToken);
        if (freshCredential == null || !freshCredential.IsVerified || !freshCredential.HasStoredCredentials() ||
            !freshCredential.MatchesHistoricalPayment(CashfreeMerchantCredential.MerchantTypeHospital, hospitalId, payment.Mode) ||
            freshCredential.EncryptedAppId != credential.EncryptedAppId || freshCredential.EncryptedSecretKey != credential.EncryptedSecretKey)
            return new(refundId, "ReviewRequired", "Original merchant credential changed during verification.");

        var trackedPayment = (await _db.HospitalPaymentTransactions.FromSqlInterpolated(
            $"SELECT * FROM HospitalPaymentTransactions WHERE Id = {payment.Id} AND HospitalId = {hospitalId} FOR UPDATE")
            .ToListAsync(cancellationToken))
            .SingleOrDefault();
        if (trackedPayment == null)
            return new Result(refundId, "ReviewRequired", "Original payment is missing.");
        await _db.Entry(trackedPayment).ReloadAsync(cancellationToken);
        if (trackedPayment.BillingId != payment.BillingId || trackedPayment.Amount != payment.Amount ||
            trackedPayment.GatewayPaymentId != payment.GatewayPaymentId || trackedPayment.GatewayOrderId != payment.GatewayOrderId ||
            trackedPayment.Mode != payment.Mode || trackedPayment.Status != "Captured" ||
            trackedPayment.PaymentSource != "Order" || trackedPayment.HospitalPaymentOrderId != order.Id ||
            trackedPayment.HospitalPaymentQrId.HasValue || trackedPayment.BillingPaymentTransactionId != payment.BillingPaymentTransactionId)
            return new Result(refundId, "ReviewRequired", "Original payment changed during gateway lookup.");

        var ledger = await _db.BillingPaymentTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == trackedPayment.BillingPaymentTransactionId && x.HospitalId == hospitalId && x.BillingId == bill.Id,
            cancellationToken);
        if (ledger == null || ledger.Status != "Paid" || ledger.PaymentMethod != "Cashfree" ||
            ledger.Amount != payment.Amount || ledger.BranchId != lockedOrder.BranchId || ledger.ReferenceNumber != payment.GatewayPaymentId)
            return new(refundId, "ReviewRequired", "Original billing payment ledger is inconsistent.");
        if (await _db.HospitalPaymentTransactions.AsNoTracking().AnyAsync(x => x.HospitalId == hospitalId &&
            x.BillingId == bill.Id && x.Status == "Captured" && x.Mode != payment.Mode, cancellationToken))
            return new(refundId, "ReviewRequired", "Invoice contains mixed gateway environments.");

        var current = (await _db.HospitalPaymentRefunds.FromSqlInterpolated(
            $"SELECT * FROM HospitalPaymentRefunds WHERE Id = {refundId} AND HospitalId = {hospitalId} FOR UPDATE")
            .ToListAsync(cancellationToken))
            .SingleOrDefault();
        if (current == null)
            return new Result(refundId, "ReviewRequired", "Local refund is missing.");
        await _db.Entry(current).ReloadAsync(cancellationToken);
        if (current.HospitalPaymentTransactionId != payment.Id || current.BillingId != refund.BillingId ||
            current.Amount != refund.Amount || current.GatewayRefundId != refund.GatewayRefundId ||
            current.Provider != "Cashfree" || current.Mode != payment.Mode || current.Currency != "INR" ||
            current.CashfreeCredentialId != order.CashfreeCredentialId || current.GatewayOrderId != order.GatewayOrderId ||
            current.GatewayPaymentId != payment.GatewayPaymentId || current.GatewayIdempotencyKey != refund.GatewayIdempotencyKey ||
            (!string.IsNullOrEmpty(current.CfRefundId) && current.CfRefundId != cfRefundId))
            return new Result(refundId, "ReviewRequired", "Local refund changed during reconciliation; retry review.");

        var otherOwner = await _db.HospitalPaymentRefunds.AsNoTracking().AnyAsync(
            x => x.Id != refundId && (x.GatewayRefundId == refund.GatewayRefundId ||
                (x.Provider == "Cashfree" && x.Mode == payment.Mode && x.CfRefundId == cfRefundId)), cancellationToken);
        if (otherOwner)
            return new Result(refundId, "ReviewRequired", "Gateway refund ID is already assigned to another local refund.");

        var otherProcessed = await _db.HospitalPaymentRefunds.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.HospitalPaymentTransactionId == payment.Id
                && x.Id != refundId && (x.Status == "processed" || x.Status == "SUCCESS"))
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0m;
        if (otherProcessed < 0m || otherProcessed > payment.Amount ||
            (status == "processed" && otherProcessed + current.Amount > payment.Amount))
            return new Result(refundId, "ReviewRequired", "Confirmed refunds exceed original payment; manual review required.");

        // Never regress a processed refund based on a late or out-of-order notification.
        if ((string.Equals(current.Status, "processed", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(current.Status, "SUCCESS", StringComparison.OrdinalIgnoreCase)) && status != "processed")
            return new Result(refundId, "ReviewRequired", "Local refund is already processed; conflicting gateway status needs review.");

        // Do not overwrite a newer non-success state with stale non-success evidence.
        if (current.Status != refund.Status && status != "processed" && current.Status != status)
            return new Result(refundId, "ReviewRequired", "Refund status changed during gateway lookup.");

        if (await _db.HospitalPaymentRefunds.AsNoTracking().AnyAsync(x => x.HospitalId == hospitalId &&
            x.BillingId == bill.Id && (x.Status == "processed" || x.Status == "SUCCESS") &&
            (x.Amount <= 0m || x.Provider != "Cashfree" || x.Mode != payment.Mode || x.Currency != "INR"), cancellationToken))
            return new(refundId, "ReviewRequired", "Historical or mixed-mode refund ledger requires review.");
        // A failed terminal refund must not regress to pending on stale evidence.
        if (current.Status == "failed" && status == "pending")
            return new(refundId, "ReviewRequired", "Conflicting terminal refund status.");

        // Retain the original merchant-generated refund ID.
        var now = DateTime.UtcNow;
        current.Status = status;
        current.CfRefundId = cfRefundId;
        current.GatewayStatus = gatewayStatus;
        current.UpdatedAtUtc = now;
        current.LastGatewayCheckAtUtc = now;
        current.LastRefundReconciliationAttemptAtUtc = now;
        if (current.RefundReconciliationAttemptCount < int.MaxValue) current.RefundReconciliationAttemptCount++;
        current.RefundRequiresManualReview = false;
        current.RefundReconciliationNotes = null;
        current.FailureCode = status == "failed" ? "GATEWAY_REFUND_FAILED" : null;
        current.FailureReason = status == "failed" ? "Cashfree independently reported failure." : null;
        if (status == "processed") current.CompletedAt ??= DateTime.UtcNow;
        else current.CompletedAt = null;

        // Flush status first so subsequent aggregate queries see this refund.
        await _db.SaveChangesAsync(cancellationToken);
        trackedPayment.RefundedAmount = await _db.HospitalPaymentRefunds
            .Where(x => x.HospitalPaymentTransactionId == payment.Id && x.HospitalId == hospitalId && (x.Status == "processed" || x.Status == "SUCCESS"))
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0m;

        {
            var paid = await _db.BillingPaymentTransactions
                .Where(x => x.BillingId == bill.Id && x.HospitalId == hospitalId && x.Status == "Paid")
                .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0m;
            var refunds = await _db.HospitalPaymentRefunds
                .Where(x => x.BillingId == bill.Id && x.HospitalId == hospitalId && (x.Status == "processed" || x.Status == "SUCCESS"))
                .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0m;
            // Dispute state alone is not evidence of a posted chargeback. Avoid
            // recomputing invoice status when an existing financial dispute impact
            // could overlap with a refund. Preserve the committed refund evidence.
            var disputeImpact = await _db.HospitalPaymentDisputes.AsNoTracking().AnyAsync(x =>
                x.HospitalId == hospitalId && x.Transaction.BillingId == bill.Id &&
                (x.Status == "Lost" || x.FinancialImpactApplied), cancellationToken);
            if (refunds > paid || paid < 0m || disputeImpact)
            {
                current.RefundRequiresManualReview = true;
                current.RefundReconciliationNotes = "Refund verified; invoice balance requires independent financial review.";
            }
            else
            {
                var netPaid = paid - refunds;
                bill.Status = netPaid >= bill.TotalAmount ? "Paid" : netPaid > 0m ? "PartiallyPaid" : "Pending";
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        if (!IsFinancialEnvironmentAllowed(_db, payment.Mode))
            return new(refundId, "ReviewRequired", "Financial database environment changed before commit.");
        await tx.CommitAsync(cancellationToken);
        if (current.RefundRequiresManualReview)
            return new(refundId, "ReviewRequired", "Refund verified; invoice requires manual review.", refund.GatewayRefundId);
        if (status == "processed") await PublishConfirmedRefundNotificationAsync(hospitalId, refundId);
        return new Result(refundId, "Reconciled", payment.Mode == "Test"
            ? $"TEST - Sandbox refund reconciled with gateway status '{status}'. No real money transferred."
            : $"Refund reconciled with gateway status '{status}'.", refund.GatewayRefundId);
    }
    private async Task PublishConfirmedRefundNotificationAsync(int hospitalId, long refundId)
    {
        if (_scopeFactory == null) return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var refund = await db.HospitalPaymentRefunds.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == refundId && x.HospitalId == hospitalId, ct);
            if (refund == null || refund.Provider != "Cashfree" || !IsFinancialEnvironmentAllowed(db, refund.Mode) ||
                refund.Status is not ("processed" or "SUCCESS") || refund.CompletedAt == null ||
                refund.RefundRequiresManualReview || refund.Amount <= 0m || refund.Currency != "INR" ||
                refund.CashfreeCredentialId is null or <= 0)
                return;

            var payment = await db.HospitalPaymentTransactions.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == refund.HospitalPaymentTransactionId &&
                    x.HospitalId == hospitalId, ct);
            if (payment == null || payment.Mode != refund.Mode || payment.Status != "Captured" ||
                payment.PaymentSource != "Order" || payment.HospitalPaymentQrId != null ||
                payment.HospitalPaymentOrderId == null || payment.BillingId != refund.BillingId ||
                payment.GatewayPaymentId != refund.GatewayPaymentId ||
                payment.GatewayOrderId != refund.GatewayOrderId ||
                payment.RefundedAmount < refund.Amount || payment.RefundedAmount > payment.Amount)
                return;

            var order = await db.HospitalPaymentOrders.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == payment.HospitalPaymentOrderId &&
                    x.HospitalId == hospitalId, ct);
            if (order == null || order.Mode != refund.Mode || order.Status != "Captured" ||
                order.CashfreeCredentialId != refund.CashfreeCredentialId ||
                order.BillingId != refund.BillingId || order.Amount != payment.Amount ||
                order.GatewayOrderId != payment.GatewayOrderId ||
                order.GatewayPaymentId != payment.GatewayPaymentId)
                return;

            var bill = await db.Billings.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == refund.BillingId && x.HospitalId == hospitalId &&
                x.PatientId == order.PatientId, ct);
            if (bill == null) return;

            var ledgerExists = await db.BillingPaymentTransactions.AsNoTracking().AnyAsync(x =>
                x.Id == payment.BillingPaymentTransactionId && x.HospitalId == hospitalId &&
                x.BillingId == bill.Id && x.BranchId == order.BranchId && x.Status == "Paid" &&
                x.PaymentMethod == "Cashfree" && x.ReferenceNumber == payment.GatewayPaymentId &&
                x.Amount == payment.Amount, ct);
            if (!ledgerExists) return;

            var recipients = await db.Users.AsNoTracking().Where(x =>
                x.HospitalId == hospitalId && x.IsActive && x.Role == "Admin")
                .Select(x => x.Id).Distinct().ToListAsync(ct);
            var title = refund.Mode == "Test" ? "TEST - Refund confirmed" : "Refund confirmed";
            var message = FormattableString.Invariant(
                $"Cashfree refund INR {refund.Amount:F2} confirmed for invoice {bill.Id}, refund {refund.Id}, branch {order.BranchId}.");
            if (refund.Mode == "Test") message = "Sandbox payment. No real money transferred. " + message;
            foreach (var id in recipients)
            {
                var target = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (await db.Notifications.AnyAsync(x => x.PatientId == null &&
                    x.TargetRoles == null && x.TargetUsers == target &&
                    x.Title == title && x.Message == message, ct)) continue;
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
            // Best-effort notification must not alter a committed refund.
            _ = ex;
        }
    }

    private bool IsFinancialEnvironmentAllowed(AppDbContext db, string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, db, mode, _environment);

    private static string? ReadId(JsonElement source, string name)
    {
        if (source.ValueKind != JsonValueKind.Object || !source.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }
}
