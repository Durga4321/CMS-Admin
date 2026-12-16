using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Globalization;

namespace AuthDemo.Services;

// =====================================================
// CASHFREE - HOSPITAL PAYMENT REFUND SERVICE
//
// Supports:
// 1. Full refunds.
// 2. Partial refunds.
// 3. Original hospital merchant credentials.
// 4. Refund balance reservation.
// 5. Duplicate refund prevention.
// 6. Gateway idempotency.
// 7. Refund reconciliation.
// 8. Historical financial record preservation.
//
// Callers must authorize Hospital Admin access.
// =====================================================

public sealed class HospitalPaymentRefundService
{
    private readonly AppDbContext _db;
    private readonly HospitalCashfreeGatewayService _gateway;
    private readonly HospitalRefundReconciliationService _reconciliation;
    private readonly ILogger<HospitalPaymentRefundService> _logger;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IConfiguration? _configuration;
    private readonly IHostEnvironment? _environment;

    public HospitalPaymentRefundService(
        AppDbContext db,
        HospitalCashfreeGatewayService gateway,
        HospitalRefundReconciliationService reconciliation,
        ILogger<HospitalPaymentRefundService> logger,
        IServiceScopeFactory? scopeFactory = null,
        IConfiguration? configuration = null,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _reconciliation = reconciliation;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _environment = environment;
    }

    // =====================================================
    // REFUND RESPONSE
    // =====================================================

    public sealed record RefundResult(
        string Status,
        string Message,
        long? RefundId = null,
        string? GatewayRefundId = null,
        decimal? Amount = null,
        bool Reused = false);

    // =====================================================
    // CREATE FULL OR PARTIAL CASHFREE REFUND
    // =====================================================

    public async Task<RefundResult> CreateAsync(
        int hospitalId,
        long transactionId,
        decimal? amount,
        string? reason,
        string idempotencyKey,
        int? requestedByUserId = null,
        CancellationToken cancellationToken = default)
    {
        // =================================================
        // VALIDATE REQUEST
        // =================================================

        if (hospitalId <= 0 || transactionId <= 0)
        {
            return new RefundResult(
                "Invalid",
                "Valid hospital and transaction IDs are required.");
        }

        if (amount.HasValue &&
            (amount.Value <= 0m ||
             decimal.Round(amount.Value, 2) != amount.Value))
        {
            return new RefundResult(
                "Invalid",
                "Refund amount must be positive with at most two decimal places.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) ||
            idempotencyKey.Length > 100 ||
            idempotencyKey != idempotencyKey.Trim())
        {
            return new RefundResult(
                "Invalid",
                "A stable refund idempotency key is required.");
        }

        if (idempotencyKey.Any(c =>
                !((c >= 'a' && c <= 'z') ||
                  (c >= 'A' && c <= 'Z') ||
                  (c >= '0' && c <= '9') ||
                  c == '-' || c == '_')))
        {
            return new RefundResult(
                "Invalid",
                "Idempotency key contains invalid characters.");
        }

        reason = reason?.Trim();

        if (reason?.Length > 300)
        {
            return new RefundResult(
                "Invalid",
                "Refund reason cannot exceed 300 characters.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        // =================================================
        // CHECK EXISTING IDEMPOTENT REFUND REQUEST
        // =================================================

        var existing = await _db.HospitalPaymentRefunds
            .AsNoTracking()
            .Where(x =>
                x.HospitalId == hospitalId &&
                x.IdempotencyKey == idempotencyKey)
            .Take(2)
            .ToListAsync(cancellationToken);

        if (existing.Count > 1)
        {
            return new RefundResult(
                "ReviewRequired",
                "Duplicate refund request records require manual review.");
        }

        if (existing.Count == 1)
        {
            return ReuseExistingRefund(
                existing[0],
                transactionId,
                amount,
                reason);
        }

        // =================================================
        // LOAD ORIGINAL CAPTURED PAYMENT
        // =================================================

        var snapshot = await _db.HospitalPaymentTransactions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == transactionId &&
                     x.HospitalId == hospitalId,
                cancellationToken);

        if (snapshot == null)
        {
            return new RefundResult(
                "NotFound",
                "Hospital payment transaction not found.");
        }

        if (snapshot.Status != "Captured" ||
            snapshot.Amount <= 0m ||
            !IsFinancialEnvironmentAllowed(_db, snapshot.Mode) ||
            decimal.Round(snapshot.Amount, 2) != snapshot.Amount ||
            snapshot.PaymentSource != "Order" ||
            !snapshot.HospitalPaymentOrderId.HasValue ||
            snapshot.HospitalPaymentQrId.HasValue ||
            string.IsNullOrWhiteSpace(snapshot.GatewayOrderId) ||
            string.IsNullOrWhiteSpace(snapshot.GatewayPaymentId))
        {
            return new RefundResult(
                "ReviewRequired",
                "Original payment is not an eligible order-backed Cashfree payment.");
        }

        // =================================================
        // LOAD ORIGINAL CASHFREE ORDER
        // =================================================

        var originalOrder = await _db.HospitalPaymentOrders
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == snapshot.HospitalPaymentOrderId &&
                    x.HospitalId == hospitalId,
                cancellationToken);

        if (originalOrder == null ||
            originalOrder.CashfreeCredentialId is null or <= 0 ||
            originalOrder.Status != "Captured" ||
            originalOrder.Mode != snapshot.Mode ||
            originalOrder.Currency != "INR" ||
            originalOrder.BillingId != snapshot.BillingId ||
            originalOrder.Amount != snapshot.Amount ||
            originalOrder.GatewayOrderId != snapshot.GatewayOrderId ||
            originalOrder.GatewayPaymentId != snapshot.GatewayPaymentId)
        {
            return new RefundResult(
                "ReviewRequired",
                "Original Cashfree order identity is inconsistent.");
        }

        var credentialId =
            originalOrder.CashfreeCredentialId.Value;

        // =================================================
        // VERIFY ORIGINAL HOSPITAL MERCHANT CREDENTIAL
        // =================================================

        var credential = await _db.CashfreeMerchantCredentials
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == credentialId &&
                    x.HospitalId == hospitalId &&
                    x.MerchantType == "Hospital" &&
                    x.Mode == snapshot.Mode &&
                    x.IsVerified,
                cancellationToken);

        if (credential == null ||
            !credential.HasStoredCredentials() ||
            !credential.MatchesHistoricalPayment(CashfreeMerchantCredential.MerchantTypeHospital, hospitalId, snapshot.Mode))
        {
            return new RefundResult(
                "ReviewRequired",
                "Original hospital Cashfree credentials are unavailable.");
        }

        // =================================================
        // INDEPENDENT CASHFREE PAYMENT VERIFICATION
        //
        // Do not hold SQL locks during gateway requests.
        // =================================================

        // Read provider refund history before reserving additional money.
        System.Text.Json.JsonElement remoteRefunds;
        try
        {
            var verified = await _gateway.FetchPaymentAsync(
                hospitalId,
                snapshot.Mode,
                snapshot.GatewayOrderId!,
                snapshot.GatewayPaymentId!,
                credentialId,
                cancellationToken);

            if (!verified.Captured ||
                verified.Currency != "INR" ||
                verified.Amount != snapshot.Amount)
            {
                return new RefundResult(
                    "ReviewRequired",
                    "Original Cashfree payment could not be verified.");
            }
            remoteRefunds = await _gateway.FetchOrderRefundsAsync(hospitalId, snapshot.Mode,
                snapshot.GatewayOrderId!, credentialId, cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Refund payment verification failed. HospitalId={HospitalId}, TransactionId={TransactionId}",
                hospitalId,
                transactionId);

            return new RefundResult(
                "GatewayUnavailable",
                "Unable to verify the original Cashfree payment. No refund was issued.");
        }

        HospitalPaymentRefund refund;

        // =================================================
        // RESERVE REFUNDABLE BALANCE
        //
        // Serialize competing refund requests against
        // the same original payment.
        // =================================================

        await using (var reservation =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken))
        {
            var payment = (await _db.HospitalPaymentTransactions
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM HospitalPaymentTransactions
                       WHERE Id = {transactionId}
                       AND HospitalId = {hospitalId}
                       FOR UPDATE")
                .AsNoTracking()
                .ToListAsync(cancellationToken))
                .SingleOrDefault();

            if (payment == null ||
                payment.Status != "Captured" ||
                payment.Amount != snapshot.Amount ||
                payment.Mode != snapshot.Mode ||
                !IsFinancialEnvironmentAllowed(_db, payment.Mode) ||
                payment.BillingPaymentTransactionId != snapshot.BillingPaymentTransactionId ||
                payment.BillingId != snapshot.BillingId ||
                payment.PaymentSource != "Order" ||
                payment.HospitalPaymentQrId.HasValue ||
                payment.HospitalPaymentOrderId !=
                    snapshot.HospitalPaymentOrderId ||
                payment.GatewayOrderId != snapshot.GatewayOrderId ||
                payment.GatewayPaymentId != snapshot.GatewayPaymentId)
            {
                return new RefundResult(
                    "ReviewRequired",
                    "Original payment changed during refund verification.");
            }

            // Revalidate the original order inside the transaction.

            var currentOrder = await _db.HospitalPaymentOrders
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x =>
                        x.Id == originalOrder.Id &&
                        x.HospitalId == hospitalId,
                    cancellationToken);

            if (currentOrder == null ||
                currentOrder.Status != "Captured" ||
                currentOrder.CashfreeCredentialId != credentialId ||
                currentOrder.BillingId != payment.BillingId ||
                currentOrder.BranchId != originalOrder.BranchId ||
                currentOrder.PatientId != originalOrder.PatientId ||
                currentOrder.Amount != payment.Amount ||
                currentOrder.Mode != payment.Mode ||
                currentOrder.Currency != "INR" ||
                currentOrder.GatewayOrderId != payment.GatewayOrderId ||
                currentOrder.GatewayPaymentId != payment.GatewayPaymentId)
            {
                return new RefundResult(
                    "ReviewRequired",
                    "Original order or merchant identity changed.");
            }

            var currentCredential = await _db.CashfreeMerchantCredentials.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == credentialId, cancellationToken);
            if (currentCredential == null || !currentCredential.IsVerified ||
                !currentCredential.MatchesHistoricalPayment(CashfreeMerchantCredential.MerchantTypeHospital, hospitalId, payment.Mode) ||
                currentCredential.EncryptedAppId != credential.EncryptedAppId ||
                currentCredential.EncryptedSecretKey != credential.EncryptedSecretKey)
                return new("ReviewRequired", "Original merchant credential changed during verification.");

            // =============================================
            // RECHECK IDEMPOTENCY UNDER SQL LOCK
            // =============================================

            var previous = await _db.HospitalPaymentRefunds
                .AsNoTracking()
                .Where(x =>
                    x.HospitalId == hospitalId &&
                    x.IdempotencyKey == idempotencyKey)
                .Take(2)
                .ToListAsync(cancellationToken);

            if (previous.Count > 1)
            {
                return new RefundResult(
                    "ReviewRequired",
                    "Duplicate refund identities require manual review.");
            }

            if (previous.Count == 1)
            {
                return ReuseExistingRefund(
                    previous[0],
                    transactionId,
                    amount,
                    reason);
            }

            // =============================================
            // VERIFY BILLING PAYMENT LEDGER
            // =============================================

            var ledger = await _db.BillingPaymentTransactions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x =>
                        x.Id == payment.BillingPaymentTransactionId &&
                        x.HospitalId == hospitalId &&
                        x.BillingId == payment.BillingId,
                    cancellationToken);

            if (ledger == null ||
                ledger.Status != "Paid" ||
                ledger.PaymentMethod != "Cashfree" ||
                ledger.ReferenceNumber != payment.GatewayPaymentId ||
                ledger.Amount != payment.Amount ||
                ledger.BranchId != currentOrder.BranchId)
            {
                return new RefundResult(
                    "ReviewRequired",
                    "Original billing payment ledger is inconsistent.");
            }

            // =============================================
            // CHECK PAYMENT DISPUTES
            //
            // Conservatively block refunds for payments
            // with unresolved or lost disputes.
            // =============================================

            var hasDispute = await _db.HospitalPaymentDisputes
                .AsNoTracking()
                .AnyAsync(
                    x =>
                        x.HospitalId == hospitalId &&
                        x.HospitalPaymentTransactionId == payment.Id &&
                        x.Status != "Won",
                    cancellationToken);

            if (hasDispute)
            {
                return new RefundResult(
                    "Conflict",
                    "Payment has a dispute requiring review before refund.");
            }

            // =============================================
            // CHECK EXISTING REFUND RESERVATIONS
            //
            // Count all refunds except definitively failed
            // refunds. Unknown and uncertain statuses
            // continue reserving the original amount.
            // =============================================

            var refundRows = await _db.HospitalPaymentRefunds
                .AsNoTracking()
                .Where(x =>
                    x.HospitalId == hospitalId &&
                    x.HospitalPaymentTransactionId == payment.Id)

                .ToListAsync(cancellationToken);

            if (refundRows.Any(x => x.Amount <= 0m || decimal.Round(x.Amount, 2) != x.Amount ||
                x.Provider != "Cashfree" || x.Mode != payment.Mode || x.CashfreeCredentialId != credentialId ||
                x.GatewayOrderId != payment.GatewayOrderId || x.GatewayPaymentId != payment.GatewayPaymentId ||
                x.Currency != "INR" || x.BillingId != payment.BillingId))
            {
                return new RefundResult(
                    "ReviewRequired",
                    "Invalid existing refund amounts require manual review.");
            }

            // Do not release a failed reservation unless the provider independently
            // confirms its exact identity and terminal failure. Unknown external
            // refunds require review rather than issuing another refund.
            var confirmedFailed = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach (var remote in remoteRefunds.EnumerateArray())
            {
                var remoteId = ReadGatewayValue(remote, "refund_id");
                if (string.IsNullOrWhiteSpace(remoteId) || !seen.Add(remoteId))
                    return new("ReviewRequired", "Ambiguous provider refund history.");
                var matches = refundRows.Where(x => x.GatewayRefundId == remoteId).Take(2).ToList();
                if (matches.Count != 1 || ReadGatewayValue(remote, "cf_payment_id") != payment.GatewayPaymentId ||
                    !remote.TryGetProperty("refund_amount", out var remoteAmount) ||
                    remoteAmount.ValueKind != System.Text.Json.JsonValueKind.Number ||
                    !remoteAmount.TryGetDecimal(out var remoteValue) || remoteValue != matches[0].Amount ||
                    (remote.TryGetProperty("refund_currency", out var currency) && currency.GetString() != "INR"))
                    return new("ReviewRequired", "Provider refund history conflicts with local records.");
                if (matches[0].Status == HospitalPaymentRefund.StatusFailed &&
                    ReadGatewayValue(remote, "refund_status") == "FAILED" && !matches[0].RefundRequiresManualReview)
                    confirmedFailed.Add(remoteId);
            }
            var reservedAmount = refundRows.Where(x => !confirmedFailed.Contains(x.GatewayRefundId)).Sum(x => x.Amount);
            var processedAmount = refundRows.Where(x => x.Status is "processed" or "SUCCESS").Sum(x => x.Amount);
            if (processedAmount != payment.RefundedAmount)
                return new("ReviewRequired", "Existing refund ledger total requires reconciliation.");

            if (reservedAmount > payment.Amount)
            {
                return new RefundResult(
                    "ReviewRequired",
                    "Existing refunds exceed the original payment.");
            }

            var refundableAmount =
                payment.Amount - reservedAmount;

            if (refundableAmount <= 0m)
            {
                return new RefundResult(
                    "Conflict",
                    "No unreserved refundable balance is available.");
            }

            // Null amount means refund the remaining
            // available refundable balance.

            var refundAmount = amount ?? refundableAmount;

            if (refundAmount <= 0m ||
                refundAmount > refundableAmount ||
                decimal.Round(refundAmount, 2) != refundAmount)
            {
                return new RefundResult(
                    "Invalid",
                    $"Refund amount cannot exceed the available balance of INR {refundableAmount:0.00}.");
            }

            // =============================================
            // GENERATE DURABLE REFUND IDENTITY
            // =============================================

            var mutationKey = Guid.NewGuid();

            var merchantRefundId =
                $"rf_{mutationKey:N}";

            var now = DateTime.UtcNow;

            // =============================================
            // CREATE LOCAL REFUND RESERVATION
            // =============================================

            refund = new HospitalPaymentRefund
            {
                HospitalPaymentTransactionId = payment.Id,

                HospitalId = hospitalId,

                BillingId = payment.BillingId,

                Provider = "Cashfree",

                CashfreeCredentialId = credentialId,

                Mode = payment.Mode,

                GatewayRefundId = merchantRefundId,

                GatewayOrderId = payment.GatewayOrderId,

                GatewayPaymentId = payment.GatewayPaymentId,

                IdempotencyKey = idempotencyKey,

                GatewayIdempotencyKey = mutationKey,

                Amount = refundAmount,

                Currency = "INR",

                Status = HospitalPaymentRefund.StatusProcessing,

                Reason = reason,

                RequestedByUserId = requestedByUserId,

                CreatedAt = now,

                UpdatedAtUtc = now,

                GatewayRequestedAtUtc = now,

                SettlementReconciliationStatus = "Pending"
            };

            _db.HospitalPaymentRefunds.Add(refund);

            await _db.SaveChangesAsync(cancellationToken);

            await reservation.CommitAsync(cancellationToken);
        }

        // Do not allow later SaveChanges calls to overwrite
        // gateway or reconciliation state with stale values.

        _db.Entry(refund).State = EntityState.Detached;

        // =================================================
        // INITIATE CASHFREE REFUND
        //
        // Local refund identity and balance reservation
        // have already been committed.
        // =================================================

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsFinancialEnvironmentAllowed(_db, refund.Mode))
            {
                await MarkForReviewAsync(hospitalId, refund.Id, "Payment environment changed before refund submission.");
                return new("ReviewRequired", "Refund reservation retained; environment changed before submission.",
                    refund.Id, refund.GatewayRefundId, refund.Amount);
            }
            var gatewayResponse = await _gateway.RefundAsync(
                hospitalId,
                refund.Mode!,
                refund.GatewayOrderId!,
                refund.GatewayPaymentId!,
                refund.GatewayRefundId,
                refund.Amount,
                refund.Reason,
                refund.CashfreeCredentialId!.Value,
                refund.GatewayIdempotencyKey!.Value,
                cancellationToken);

            // =============================================
            // EXTRACT GATEWAY RESPONSE METADATA
            // =============================================

            var cfRefundId =
                ReadGatewayValue(
                    gatewayResponse,
                    "cf_refund_id");

            var gatewayStatus =
                ReadGatewayValue(
                    gatewayResponse,
                    "refund_status");

            if (cfRefundId?.Length > 150 ||
                gatewayStatus?.Length > 50)
            {
                throw new InvalidOperationException(
                    "Cashfree refund response contains invalid metadata.");
            }

            var updatedAt = DateTime.UtcNow;

            // Preserve any state already advanced by
            // another reconciliation process.

            await _db.HospitalPaymentRefunds
                .Where(x =>
                    x.Id == refund.Id &&
                    x.HospitalId == hospitalId &&
                    x.Status == HospitalPaymentRefund.StatusProcessing &&
                    x.Mode == refund.Mode && x.CashfreeCredentialId == refund.CashfreeCredentialId &&
                    x.GatewayRefundId == refund.GatewayRefundId &&
                    (x.CfRefundId == null || x.CfRefundId == cfRefundId))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            x => x.CfRefundId,
                            cfRefundId)
                        .SetProperty(
                            x => x.GatewayStatus,
                            gatewayStatus)
                        .SetProperty(
                            x => x.UpdatedAtUtc,
                            updatedAt),
                    cancellationToken);

            // =============================================
            // INDEPENDENT REFUND RECONCILIATION
            //
            // Never directly subtract the refund amount
            // from the invoice based only on the creation
            // API response.
            //
            // The reconciliation service owns the final
            // verified refund and invoice balance updates.
            // =============================================

            var reconciliation =
                await _reconciliation.ReconcileAsync(
                    hospitalId,
                    refund.Id,
                    cancellationToken);

            var current = await _db.HospitalPaymentRefunds
                .AsNoTracking()
                .SingleAsync(
                    x =>
                        x.Id == refund.Id &&
                        x.HospitalId == hospitalId,
                    cancellationToken);

            if (reconciliation.Outcome != "Reconciled")
            {
                await MarkForReviewAsync(
                    hospitalId,
                    refund.Id,
                    "Refund request submitted but independent reconciliation is incomplete.");

                return new RefundResult(
                    "ReviewRequired",
                    "Refund outcome requires reconciliation. Do not submit another refund.",
                    refund.Id,
                    refund.GatewayRefundId,
                    refund.Amount);
            }

            _logger.LogInformation(
                "Cashfree refund reconciled. HospitalId={HospitalId}, RefundId={RefundId}, Status={Status}",
                hospitalId,
                refund.Id,
                current.Status);

            // The reconciliation transaction has completed. Notification failure
            // must never change the refund result or trigger another gateway refund.
            await PublishConfirmedRefundNotificationAsync(hospitalId, current.Id);

            return new RefundResult(
                current.Status,
                current.Status switch
                {
                    "processed" =>
                        "Refund successfully verified and reconciled.",

                    "pending" =>
                        "Refund submitted and awaiting Cashfree confirmation.",

                    "failed" =>
                        "Cashfree reported that the refund failed.",

                    _ =>
                        "Refund requires further status verification."
                },
                current.Id,
                current.GatewayRefundId,
                current.Amount);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            // Cancellation is not proof that Cashfree
            // did not receive the refund request.

            await MarkForReviewAsync(
                hospitalId,
                refund.Id,
                "Refund processing was interrupted. Verify gateway status.");

            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Cashfree refund outcome uncertain. HospitalId={HospitalId}, RefundId={RefundId}",
                hospitalId,
                refund.Id);

            // =============================================
            // UNCERTAIN REFUND OUTCOME
            //
            // Do not mark a timeout as a confirmed failure.
            // Do not release the refund reservation.
            // Do not automatically create another refund.
            // =============================================

            await MarkForReviewAsync(
                hospitalId,
                refund.Id,
                "Gateway refund outcome is uncertain. Independent reconciliation is required.");

            return new RefundResult(
                "ReviewRequired",
                "Refund outcome could not be confirmed. Check the existing refund before retrying.",
                refund.Id,
                refund.GatewayRefundId,
                refund.Amount);
        }
    }

    // Best-effort dashboard notice after independent reconciliation. A fresh
    // scope isolates notification writes from the financial DbContext.
    // Later reconciliation requests must use the same deduplication convention.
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
                var target = id.ToString(CultureInfo.InvariantCulture);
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
            _logger.LogWarning("Refund notification failed. HospitalId={HospitalId}, RefundId={RefundId}, ErrorType={ErrorType}",
                hospitalId, refundId, ex.GetType().Name);
        }
    }

    // =====================================================
    // REUSE EXISTING REFUND REQUEST
    // =====================================================

    private RefundResult ReuseExistingRefund(
        HospitalPaymentRefund refund,
        long transactionId,
        decimal? amount,
        string? reason)
    {
        if (refund.Provider != "Cashfree" ||
            refund.HospitalPaymentTransactionId != transactionId ||
            (amount.HasValue && refund.Amount != amount.Value) ||
            !string.Equals(
                refund.Reason ?? "",
                reason ?? "",
                StringComparison.Ordinal))
        {
            return new RefundResult(
                "Conflict",
                "This idempotency key belongs to a different refund request.");
        }

        if (!IsFinancialEnvironmentAllowed(_db, refund.Mode))
            return new("ReviewRequired", "Existing refund belongs to a different or unverified payment environment.");
        return new RefundResult(
            refund.Status,
            "Existing refund returned. No duplicate refund was created.",
            refund.Id,
            refund.GatewayRefundId,
            refund.Amount,
            Reused: true);
    }

    // =====================================================
    // MARK UNCERTAIN REFUND FOR MANUAL REVIEW
    //
    // Never overwrite an already processed or definitively
    // failed refund.
    // =====================================================

    private async Task MarkForReviewAsync(
        int hospitalId,
        long refundId,
        string message)
    {
        try
        {
            using var timeout =
                new CancellationTokenSource(
                    TimeSpan.FromSeconds(10));

            var now = DateTime.UtcNow;

            await _db.HospitalPaymentRefunds
                .Where(x =>
                    x.Id == refundId &&
                    x.HospitalId == hospitalId &&
                    x.Status != HospitalPaymentRefund.StatusProcessed &&
                    x.Status != HospitalPaymentRefund.StatusFailed &&
                    x.Status != "SUCCESS")
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            x => x.Status,
                            HospitalPaymentRefund.StatusReviewRequired)
                        .SetProperty(
                            x => x.RefundRequiresManualReview,
                            true)
                        .SetProperty(
                            x => x.RefundReconciliationNotes,
                            message)
                        .SetProperty(
                            x => x.UpdatedAtUtc,
                            now),
                    timeout.Token);
        }
        catch (Exception ex)
        {
            // The original committed Processing reservation
            // remains in the database if this update fails.

            _logger.LogError(
                ex,
                "Unable to flag refund {RefundId} for manual review.",
                refundId);
        }
    }

    // =====================================================
    // READ CASHFREE RESPONSE FIELD
    //
    // Gateway identifiers may be JSON strings or numbers.
    // =====================================================

    private bool IsFinancialEnvironmentAllowed(AppDbContext db, string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, db, mode, _environment);

    private static string? ReadGatewayValue(
        System.Text.Json.JsonElement response,
        string name)
    {
        if (response.ValueKind !=
                System.Text.Json.JsonValueKind.Object ||
            !response.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String =>
                value.GetString(),

            System.Text.Json.JsonValueKind.Number =>
                value.GetRawText(),

            _ => null
        };
    }
}