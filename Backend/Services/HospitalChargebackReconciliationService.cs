using System;
using System.Linq;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// Hospital Cashfree chargeback reconciliation.
//
// A dispute status alone is not proof of a financial debit.
//
// Financial posting requires independently verified
// settlement-level and transaction-level gateway evidence.
public sealed class HospitalChargebackReconciliationService
{
    private readonly AppDbContext _db;

    private readonly HospitalPaymentDisputeService _disputes;

    private readonly ILogger<HospitalChargebackReconciliationService>
        _logger;

    public HospitalChargebackReconciliationService(
        AppDbContext db,
        HospitalPaymentDisputeService disputes,
        ILogger<HospitalChargebackReconciliationService> logger)
    {
        _db = db;
        _disputes = disputes;
        _logger = logger;
    }

    // =========================================================
    // RECONCILIATION RESULT
    // =========================================================

    public sealed record Result(
        string Status,
        string Message,
        long? DisputeId = null,
        object? Data = null);

    // =========================================================
    // VALIDATION HELPERS
    // =========================================================

    private static bool ValidAmount(decimal amount)
    {
        return amount >= 0m &&
               decimal.Round(amount, 2) == amount;
    }

    private static bool ValidPositiveAmount(decimal amount)
    {
        return amount > 0m && ValidAmount(amount);
    }

    private static bool ValidOptionalAmount(decimal? amount)
    {
        return !amount.HasValue ||
               ValidAmount(amount.Value);
    }

    private static bool ValidId(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               value.Length <= 150 &&
               value == value.Trim() &&
               System.Text.RegularExpressions.Regex.IsMatch(
                   value,
                   @"\A[A-Za-z0-9_-]+\z");
    }

    // =========================================================
    // CHARGEBACK RECONCILIATION
    // =========================================================

    public async Task<Result> ReconcileAsync(
        int hospitalId,
        long disputeId,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0)
        {
            return new(
                "Forbidden",
                "Hospital required.");
        }

        if (disputeId <= 0)
        {
            return new(
                "Invalid",
                "Valid dispute ID required.");
        }

        try
        {
            ct.ThrowIfCancellationRequested();

            // =================================================
            // STEP 1: VERIFY REMOTE DISPUTE EVIDENCE
            // =================================================

            var verified = await _disputes.ReconcileAsync(
                hospitalId,
                disputeId,
                ct);

            if (verified.Status != "RemoteEvidenceRetrieved")
            {
                return new(
                    verified.Status,
                    verified.Message,
                    disputeId);
            }

            // Obtain a consistent local financial snapshot.
            // No external gateway calls inside this transaction.

            await using var tx =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    ct);

            // =================================================
            // STEP 2: VALIDATE ORIGINAL DISPUTE
            // =================================================

            var d = await _db.HospitalPaymentDisputes
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id == disputeId &&
                         x.HospitalId == hospitalId,
                    ct);

            if (d == null)
            {
                return new(
                    "NotFound",
                    "Dispute not found.",
                    disputeId);
            }

            if (d.Provider != "Cashfree" ||
                d.CashfreeCredentialId is null or <= 0 ||
                d.Mode is not ("Test" or "Live") ||
                d.Currency != "INR" ||
                !ValidPositiveAmount(d.Amount) ||
                !ValidId(d.GatewayDisputeId) ||
                !ValidId(d.GatewayPaymentId) ||
                !ValidId(d.GatewayOrderId) ||
                !d.LastGatewayCheckAtUtc.HasValue)
            {
                return new(
                    "ReviewRequired",
                    "Original Cashfree dispute identity is incomplete.",
                    disputeId);
            }

            // =================================================
            // STEP 3: VALIDATE CAPTURED PAYMENT
            // =================================================

            var p = await _db.HospitalPaymentTransactions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id ==
                         d.HospitalPaymentTransactionId &&
                         x.HospitalId == hospitalId,
                    ct);

            if (p == null ||
                p.Status != "Captured" ||
                p.PaymentSource != "Order" ||
                p.Mode != d.Mode ||
                !ValidPositiveAmount(p.Amount) ||
                p.Amount < d.Amount ||
                p.HospitalPaymentQrId.HasValue ||
                !p.HospitalPaymentOrderId.HasValue ||
                p.GatewayPaymentId != d.GatewayPaymentId ||
                p.GatewayOrderId != d.GatewayOrderId ||
                (d.HospitalPaymentOrderId.HasValue &&
                 d.HospitalPaymentOrderId !=
                 p.HospitalPaymentOrderId) ||
                (d.BillingId.HasValue &&
                 d.BillingId != p.BillingId))
            {
                return new(
                    "ReviewRequired",
                    "Original captured payment mapping is inconsistent.",
                    disputeId);
            }

            // =================================================
            // STEP 4: VALIDATE ORIGINAL PAYMENT ORDER
            // =================================================

            var order = await _db.HospitalPaymentOrders
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id ==
                         p.HospitalPaymentOrderId &&
                         x.HospitalId == hospitalId,
                    ct);

            if (order == null ||
                order.CashfreeCredentialId !=
                d.CashfreeCredentialId ||
                order.Mode != d.Mode ||
                order.Status != "Captured" ||
                order.Amount != p.Amount ||
                order.Currency != "INR" ||
                order.BillingId != p.BillingId ||
                order.GatewayPaymentId != p.GatewayPaymentId ||
                order.GatewayOrderId != p.GatewayOrderId ||
                d.GatewayOrderId != order.GatewayOrderId ||
                d.BranchId != order.BranchId)
            {
                return new(
                    "ReviewRequired",
                    "Original merchant or branch mapping is inconsistent.",
                    disputeId);
            }

            // =================================================
            // STEP 5: VALIDATE MERCHANT CREDENTIAL
            // =================================================

            var credential = await _db.CashfreeMerchantCredentials
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id == d.CashfreeCredentialId &&
                         x.HospitalId == hospitalId &&
                         x.MerchantType == "Hospital" &&
                         x.Mode == d.Mode &&
                         x.IsVerified,
                    ct);

            if (credential == null ||
                !credential.HasStoredCredentials() ||
                !credential.MatchesMerchant(
                    "Hospital",
                    hospitalId,
                    d.Mode!))
            {
                return new(
                    "ReviewRequired",
                    "Original Cashfree merchant ownership could not be verified.",
                    disputeId);
            }

            // =================================================
            // STEP 6: VALIDATE BILLING OWNERSHIP
            // =================================================

            var bill = await _db.Billings
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id == p.BillingId &&
                         x.HospitalId == hospitalId,
                    ct);

            if (bill == null ||
                bill.BranchId != order.BranchId ||
                bill.PatientId != order.PatientId)
            {
                return new(
                    "ReviewRequired",
                    "Original invoice ownership is inconsistent.",
                    disputeId);
            }

            // =================================================
            // STEP 7: VALIDATE BILLING LEDGER
            // =================================================

            var ledger = await _db.BillingPaymentTransactions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id ==
                         p.BillingPaymentTransactionId &&
                         x.HospitalId == hospitalId &&
                         x.BillingId == p.BillingId,
                    ct);

            if (ledger == null ||
                ledger.PaymentMethod != "Cashfree" ||
                ledger.Status != "Paid" ||
                ledger.Amount != p.Amount ||
                ledger.BranchId != order.BranchId ||
                ledger.ReferenceNumber != p.GatewayPaymentId)
            {
                return new(
                    "ReviewRequired",
                    "Original Cashfree billing ledger is inconsistent.",
                    disputeId);
            }

            // Detect duplicate captured payment records.

            var capturedPaymentCount =
                await _db.HospitalPaymentTransactions
                    .AsNoTracking()
                    .CountAsync(
                        x => x.GatewayPaymentId ==
                             p.GatewayPaymentId,
                        ct);

            var ledgerCount =
                await _db.BillingPaymentTransactions
                    .AsNoTracking()
                    .CountAsync(
                        x => x.PaymentMethod == "Cashfree" &&
                             x.ReferenceNumber ==
                             p.GatewayPaymentId,
                        ct);

            if (capturedPaymentCount != 1 ||
                ledgerCount != 1)
            {
                return new(
                    "ReviewRequired",
                    "Duplicate payment or billing ledger detected.",
                    disputeId);
            }

            // =================================================
            // STEP 8: VALIDATE STORED FINANCIAL VALUES
            // =================================================

            if (!ValidOptionalAmount(d.ChargebackAmount) ||
                !ValidOptionalAmount(d.ReversedAmount) ||
                !ValidOptionalAmount(d.DisputeFeeAmount) ||
                !ValidOptionalAmount(d.DisputeTaxAmount) ||
                !ValidOptionalAmount(d.FinancialImpactAmount))
            {
                return new(
                    "ReviewRequired",
                    "Invalid stored chargeback financial values.",
                    disputeId);
            }

            if (d.ChargebackAmount.HasValue &&
                d.ChargebackAmount.Value > d.Amount)
            {
                return new(
                    "ReviewRequired",
                    "Chargeback principal exceeds disputed amount.",
                    disputeId);
            }

            if (d.ReversedAmount.HasValue &&
                (!d.ChargebackAmount.HasValue ||
                 d.ReversedAmount.Value >
                 d.ChargebackAmount.Value))
            {
                return new(
                    "ReviewRequired",
                    "Stored reversal exceeds verified chargeback principal.",
                    disputeId);
            }

            // Existing flags must not be treated as independent
            // proof that Cashfree performed a financial operation.

            var existingPostingInconsistent =
                (d.FinancialImpactApplied &&
                 (!d.FinancialImpactAmount.HasValue ||
                  !d.FinancialImpactAppliedAtUtc.HasValue)) ||

                (!d.FinancialImpactApplied &&
                 d.FinancialImpactAppliedAtUtc.HasValue) ||

                (d.FinancialReversalApplied &&
                 (!d.FinancialImpactApplied ||
                  !d.FinancialReversalAppliedAtUtc.HasValue ||
                  !d.ReversedAmount.HasValue ||
                  d.ReversedAmount.Value <= 0m));

            if (existingPostingInconsistent)
            {
                return new(
                    "ReviewRequired",
                    "Existing chargeback posting flags are inconsistent.",
                    disputeId);
            }

            // =================================================
            // STEP 9: REFUND EXPOSURE CALCULATION
            // =================================================

            var refundRows =
                await _db.HospitalPaymentRefunds
                    .AsNoTracking()
                    .Where(
                        x => x.HospitalPaymentTransactionId ==
                             p.Id)
                    .ToListAsync(ct);

            if (refundRows.Any(
                x => x.HospitalId != hospitalId ||
                     !ValidPositiveAmount(x.Amount)))
            {
                return new(
                    "ReviewRequired",
                    "Invalid refund ownership or amount detected.",
                    disputeId);
            }

            var completedRefunds = refundRows
                .Where(
                    x => x.Status == "processed" ||
                         x.Status == "SUCCESS")
                .Sum(x => x.Amount);

            // Unknown and pending refund states must
            // remain reserved until independently resolved.

            var otherRefunds = refundRows
                .Where(
                    x => x.Status != "processed" &&
                         x.Status != "SUCCESS" &&
                         x.Status != "failed" &&
                         x.Status != "FAILED")
                .Sum(x => x.Amount);

            var refundExposure =
                completedRefunds + otherRefunds;

            var refundExceedsPayment =
                refundExposure > p.Amount;

            // Compare existing payment refund aggregate with
            // completed individual refund records.

            var refundAggregateMismatch =
                p.RefundedAmount != completedRefunds;

            // =================================================
            // STEP 10: OTHER DISPUTE EXPOSURE
            // =========================================================

            var otherDisputeRows =
                await _db.HospitalPaymentDisputes
                    .AsNoTracking()
                    .Where(
                        x => x.HospitalPaymentTransactionId ==
                             p.Id &&
                             x.Id != d.Id)
                    .ToListAsync(ct);

            if (otherDisputeRows.Any(
                x => x.HospitalId != hospitalId ||
                     x.Provider != "Cashfree" ||
                     x.Mode != d.Mode ||
                     x.CashfreeCredentialId !=
                     d.CashfreeCredentialId ||
                     x.GatewayPaymentId !=
                     p.GatewayPaymentId ||
                     x.Currency != "INR" ||
                     !ValidPositiveAmount(x.Amount)))
            {
                return new(
                    "ReviewRequired",
                    "Related dispute ownership or identity is inconsistent.",
                    disputeId);
            }

            // A locally won dispute is not sufficient to release
            // financial exposure unless its financial reversal
            // has also been independently established.
            //
            // Until settlement evidence integration is complete,
            // reserve all related disputed principal conservatively.

            var otherDisputes = otherDisputeRows
                .Sum(x => x.Amount);

            var exposure =
                completedRefunds +
                otherRefunds +
                otherDisputes +
                d.Amount;

            var potentialOverlap =
                exposure > p.Amount;

            var remainingUnreservedEstimate =
                Math.Max(0m, p.Amount - exposure);

            // =================================================
            // STEP 11: DURABLE DISPUTE ACTION REVIEW
            // =================================================

            var pendingActionCount =
                await _db.HospitalPaymentDisputeActions
                    .AsNoTracking()
                    .CountAsync(
                        x => x.HospitalId == hospitalId &&
                             x.HospitalPaymentDisputeId ==
                             disputeId &&
                             (
                                 x.Status == "Requested" ||
                                 x.Status == "Processing" ||
                                 x.Status == "Submitted" ||
                                 x.Status == "Unknown" ||
                                 x.Status == "ReviewRequired"
                             ),
                        ct);

            var confirmedActionCount =
                await _db.HospitalPaymentDisputeActions
                    .AsNoTracking()
                    .CountAsync(
                        x => x.HospitalId == hospitalId &&
                             x.HospitalPaymentDisputeId ==
                             disputeId &&
                             x.Status == "Confirmed" &&
                             x.GatewayActionPerformed &&
                             x.GatewayActionVerified &&
                             x.VerifiedAtUtc != null,
                        ct);

            // Confirmed dispute actions are not proof
            // that money was debited or reversed.

            // =================================================
            // STEP 12: SETTLEMENT REFERENCE REVIEW
            // =================================================

            var debitSettlementReferenceExists = false;

            var reversalSettlementReferenceExists = false;

            if (ValidId(d.GatewaySettlementId))
            {
                debitSettlementReferenceExists =
                    await _db.HospitalGatewaySettlements
                        .AsNoTracking()
                        .AnyAsync(
                            x => x.HospitalId == hospitalId &&
                                 x.Provider == "Cashfree" &&
                                 x.Mode == d.Mode &&
                                 x.CashfreeCredentialId ==
                                 d.CashfreeCredentialId &&
                                 x.SettlementId ==
                                 d.GatewaySettlementId,
                            ct);
            }

            if (ValidId(d.GatewayReversalSettlementId))
            {
                reversalSettlementReferenceExists =
                    await _db.HospitalGatewaySettlements
                        .AsNoTracking()
                        .AnyAsync(
                            x => x.HospitalId == hospitalId &&
                                 x.Provider == "Cashfree" &&
                                 x.Mode == d.Mode &&
                                 x.CashfreeCredentialId ==
                                 d.CashfreeCredentialId &&
                                 x.SettlementId ==
                                 d.GatewayReversalSettlementId,
                            ct);
            }

            // Read the durable adjustment ledger within the same snapshot.
            // Unattributed candidates are visible only by pinned settlement reference.
            // Never match a candidate to a dispute using its amount alone.
            var adjustmentQuery = _db.HospitalChargebackAdjustments.AsNoTracking()
                .Where(x => x.HospitalId == hospitalId &&
                    x.Provider == "Cashfree" && x.Mode == d.Mode &&
                    x.CashfreeCredentialId == d.CashfreeCredentialId &&
                    x.Currency == "INR");

            var linkedAdjustments = adjustmentQuery.Where(x =>
                x.HospitalPaymentDisputeId == d.Id);
            var linkedAdjustmentCount = await linkedAdjustments.CountAsync(ct);
            var inconsistentAdjustmentCount = await linkedAdjustments.CountAsync(x =>
                x.HospitalPaymentTransactionId != p.Id ||
                x.BillingId != p.BillingId || x.BranchId != order.BranchId ||
                x.GatewayDisputeId != d.GatewayDisputeId ||
                x.GatewayPaymentId != p.GatewayPaymentId ||
                x.GatewayOrderId != p.GatewayOrderId, ct);
            var linkedPostedCount = await linkedAdjustments.CountAsync(x =>
                x.Status == HospitalChargebackAdjustment.StatusPosted ||
                x.FinancialImpactApplied, ct);

            var debitReference = debitSettlementReferenceExists ? d.GatewaySettlementId : null;
            var reversalReference = reversalSettlementReferenceExists ? d.GatewayReversalSettlementId : null;
            var unattributedCandidateCount = await adjustmentQuery.CountAsync(x =>
                x.HospitalPaymentDisputeId == null &&
                x.HospitalPaymentTransactionId == null &&
                (x.Status == HospitalChargebackAdjustment.StatusCandidate ||
                 x.Status == HospitalChargebackAdjustment.StatusReviewRequired) &&
                ((debitReference != null && x.GatewaySettlementId == debitReference) ||
                 (reversalReference != null && x.GatewaySettlementId == reversalReference)), ct);

            // These counts are diagnostics only. Do not include unverified events
            // in exposure totals or promote any event to Verified/Posted.

            // Matching settlement references do not establish
            // transaction-level debit or reversal evidence.

            // =================================================
            // STEP 13: STORED FINANCIAL EXPOSURE
            // =================================================

            var storedChargebackPrincipal =
                d.ChargebackAmount ?? 0m;

            var storedReversalPrincipal =
                d.ReversedAmount ?? 0m;

            var storedDisputeFee =
                d.DisputeFeeAmount ?? 0m;

            var storedDisputeTax =
                d.DisputeTaxAmount ?? 0m;

            var storedNetChargebackPrincipal =
                storedChargebackPrincipal -
                storedReversalPrincipal;

            var storedNetFinancialExposure =
                storedNetChargebackPrincipal +
                storedDisputeFee +
                storedDisputeTax;

            // These are stored estimates only.
            // Fee reversals and tax adjustments need their
            // own independently verified settlement entries.

            // =================================================
            // STEP 14: REVIEW REASONS
            // =================================================

            var reviewReasons =
                new System.Collections.Generic.List<string>();

            if (potentialOverlap)
            {
                reviewReasons.Add(
                    "Combined refund and dispute exposure exceeds the original payment.");
            }

            if (refundExceedsPayment)
            {
                reviewReasons.Add(
                    "Refund exposure exceeds the original captured payment.");
            }

            if (refundAggregateMismatch)
            {
                reviewReasons.Add(
                    "Stored refunded amount differs from completed refund records.");
            }

            if (pendingActionCount > 0)
            {
                reviewReasons.Add(
                    "Unresolved dispute actions exist.");
            }

            if (d.RequiresManualReview)
            {
                reviewReasons.Add(
                    "Dispute requires manual review.");
            }

            if (d.FinancialImpactApplied ||
                d.FinancialReversalApplied)
            {
                reviewReasons.Add(
                    "Existing financial postings must be independently reconciled before further adjustments.");
            }

            if (inconsistentAdjustmentCount > 0)
                reviewReasons.Add("Linked adjustment identity is inconsistent with the original payment.");
            if (linkedPostedCount > 0)
                reviewReasons.Add("Existing adjustment postings require independent accounting reconciliation.");
            if (unattributedCandidateCount > 0)
                reviewReasons.Add("Unattributed settlement candidates exist; dispute identity must be independently verified.");

            reviewReasons.Add(
                "Independent Cashfree chargeback debit and reversal evidence is required.");

            // =================================================
            // STEP 15: RETURN CONSISTENT REVIEW RESULT
            // =================================================

            var result = new Result(
                "ReviewRequired",

                "Chargeback financial exposure calculated. " +
                "Verified settlement evidence is required " +
                "before financial posting.",

                d.Id,

                new
                {
                    // Ownership and original identity.

                    hospitalId,

                    branchId = order.BranchId,

                    billingId = p.BillingId,

                    transactionId = p.Id,

                    localOrderId = order.Id,

                    cashfreeCredentialId =
                        d.CashfreeCredentialId,

                    provider = "Cashfree",

                    mode = d.Mode,

                    gatewayDisputeId =
                        d.GatewayDisputeId,

                    gatewayPaymentId =
                        d.GatewayPaymentId,

                    gatewayOrderId =
                        d.GatewayOrderId,

                    gatewayStatus =
                        d.GatewayStatus,

                    localStatus =
                        d.Status,

                    currency =
                        d.Currency,

                    // Original payment and refund exposure.

                    originalPaymentAmount =
                        p.Amount,

                    disputeAmount =
                        d.Amount,

                    completedRefunds,

                    otherRefundExposure =
                        otherRefunds,

                    totalRefundExposure =
                        refundExposure,

                    storedRefundedAmount =
                        p.RefundedAmount,

                    refundAggregateMismatch,

                    refundExceedsPayment,

                    // Dispute exposure.

                    otherDisputedAmount =
                        otherDisputes,

                    totalReservedExposure =
                        exposure,

                    potentialOverlap,

                    remainingUnreservedEstimate,

                    // Stored chargeback evidence.
                    // Not independently verified financial values.

                    storedChargebackPrincipal,

                    storedReversalPrincipal,

                    storedDisputeFee,

                    storedDisputeTax,

                    storedNetChargebackPrincipal,

                    storedNetFinancialExposure,

                    financialAmountsIndependentlyVerified =
                        false,

                    // Existing financial posting flags.

                    existingFinancialImpactApplied =
                        d.FinancialImpactApplied,

                    existingFinancialReversalApplied =
                        d.FinancialReversalApplied,

                    existingFinancialImpactAmount =
                        d.FinancialImpactAmount,

                    existingFinancialImpactAppliedAtUtc =
                        d.FinancialImpactAppliedAtUtc,

                    existingFinancialReversalAppliedAtUtc =
                        d.FinancialReversalAppliedAtUtc,

                    // Durable action information.

                    pendingActionCount,

                    confirmedActionCount,

                    // Settlement references.

                    d.GatewaySettlementId,

                    d.GatewayReversalSettlementId,

                    debitSettlementReferenceExists,

                    reversalSettlementReferenceExists,

                    settlementReconciliationStatus =
                        d.SettlementReconciliationStatus,

                    // Durable adjustment diagnostics; not financial evidence.
                    linkedAdjustmentCount,
                    inconsistentAdjustmentCount,
                    linkedPostedCount,
                    unattributedSettlementCandidateCount = unattributedCandidateCount,
                    candidateAttributionVerified = false,

                    // Independent verification flags.

                    originalPaymentMappingVerified =
                        true,

                    chargebackDebitVerified =
                        false,

                    chargebackReversalVerified =
                        false,

                    disputeFeeVerified =
                        false,

                    disputeTaxVerified =
                        false,

                    // Financial safety.

                    financialPostingEnabled =
                        false,

                    financialImpactChanged =
                        false,

                    invoiceChanged =
                        false,

                    revenueChanged =
                        false,

                    requiresManualReview =
                        true,

                    reviewReasons,

                    reviewedAtUtc =
                        DateTime.UtcNow
                });

            await tx.CommitAsync(ct);

            return result;
        }

        // =====================================================
        // EXCEPTION HANDLING
        // =====================================================

        catch (OperationCanceledException)
            when (ct.IsCancellationRequested)
        {
            throw;
        }

        catch (DbUpdateConcurrencyException)
        {
            return new(
                "ReviewRequired",
                "Chargeback records changed during reconciliation.",
                disputeId);
        }

        catch (Exception ex)
        {
            _logger.LogWarning(
                "Chargeback reconciliation failed. " +
                "HospitalId={HospitalId}, " +
                "DisputeId={DisputeId}, " +
                "ErrorType={ErrorType}",

                hospitalId,
                disputeId,
                ex.GetType().Name);

            return new(
                "GatewayUnavailable",
                "Chargeback reconciliation unavailable. " +
                "No financial posting performed.",
                disputeId);
        }

        finally
        {
            _db.ChangeTracker.Clear();
        }
    }
}