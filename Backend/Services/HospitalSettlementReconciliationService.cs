using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Services;

// Change #19: Reconcile provider settlement evidence with local hospital ledger.
// No billing/payment/refund financial state is changed here.
public sealed class HospitalSettlementReconciliationService
{
    private readonly AppDbContext _db;
    private readonly ICashfreeSettlementEvidenceProvider? _evidenceProvider;
    private readonly IConfiguration _configuration;
    private readonly HospitalSettlementReconciliationLockService _lockService;
    private readonly IHostEnvironment? _environment;

    public HospitalSettlementReconciliationService(
        AppDbContext db,
        IConfiguration configuration,
        HospitalSettlementReconciliationLockService lockService,
        ICashfreeSettlementEvidenceProvider? evidenceProvider = null,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _evidenceProvider = evidenceProvider;
        _configuration = configuration;
        _lockService = lockService;
        _environment = environment;
    }

    public sealed record Result(
        long SettlementId,
        string GatewaySettlementId,
        string Status,
        int MatchedPayments,
        int MatchedRefunds,
        int UnmatchedTransactions,
        decimal Difference,
        string? Notes);

    // Manual requests and background workers share the same database-backed lock.
    // Keep the lock for the gateway fetch AND the database transaction.
    public Task<Result> ReconcileAsync(
        int hospitalId,
        long settlementRecordId,
        CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0) throw new ArgumentOutOfRangeException(nameof(hospitalId));
        if (settlementRecordId <= 0) throw new ArgumentOutOfRangeException(nameof(settlementRecordId));
        if (!_configuration.GetValue<bool>("Payments:HospitalSettlementReconciliation:CashfreeEvidenceVerified"))
            throw new InvalidOperationException("Gateway settlement evidence is not yet verified.");

        return _lockService.ExecuteAsync(
            hospitalId, settlementRecordId,
            token => ReconcileUnderLockAsync(hospitalId, settlementRecordId, token),
            cancellationToken);
    }

    private async Task<Result> ReconcileUnderLockAsync(
        int hospitalId,
        long settlementRecordId,
        CancellationToken cancellationToken)
    {
        // Service-level guard protects both HTTP and background callers.
        if (!_configuration.GetValue<bool>("Payments:HospitalSettlementReconciliation:CashfreeEvidenceVerified"))
            throw new InvalidOperationException("Gateway settlement evidence is not yet verified.");

        if (hospitalId <= 0 || settlementRecordId <= 0)
            throw new ArgumentOutOfRangeException(nameof(settlementRecordId));

        var settlement = await _db.HospitalGatewaySettlements
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == settlementRecordId &&
                x.HospitalId == hospitalId, cancellationToken)
            ?? throw new KeyNotFoundException("Hospital settlement not found.");

        // Never infer Cashfree ownership for a historical Razorpay or unpinned row.
        ValidateSettlementIdentity(settlement);
        EnsureLiveSettlementEnvironment();

        // Re-check eligibility after acquiring the database application lock.
        // This makes repeated manual requests and competing workers idempotent.
        if (string.Equals(settlement.ReconciliationStatus, "Matched", StringComparison.OrdinalIgnoreCase) &&
            !settlement.RequiresManualReview && settlement.GatewayEvidenceComplete &&
            settlement.SettlementDifference == 0m && settlement.UnmatchedTransactionCount == 0)
            return new Result(settlement.Id, settlement.SettlementId, "Matched",
                settlement.MatchedPaymentCount, settlement.MatchedRefundCount,
                settlement.UnmatchedTransactionCount, settlement.SettlementDifference,
                settlement.ReconciliationNotes ?? "Transaction matching only; independent bank credit is not established by this service.");

        if (settlement.RequiresManualReview || settlement.RetryDisabled ||
            (settlement.NextReconciliationAttemptAtUtc.HasValue &&
             settlement.NextReconciliationAttemptAtUtc.Value > DateTime.UtcNow) ||
            string.Equals(settlement.ReconciliationStatus, "Review", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Settlement requires manual review; do not automatically retry it without an explicit review/reset workflow.");

        if (!string.Equals(settlement.ReconciliationStatus, "Pending", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Settlement is not pending reconciliation.");

        if (settlement.Mode != "Live")
            throw new InvalidOperationException("Actual settlement reconciliation requires Live payments.");
        if (string.IsNullOrWhiteSpace(settlement.SettlementId))
            throw new InvalidOperationException("Settlement has no gateway ID.");

        // Do not mark a payout matched unless the provider reports it as processed.
        if (!string.Equals(settlement.Status, "processed", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only processed Cashfree settlements can be reconciled.");

        // Resolve the credential from existing database evidence. Never select
        // the current active credential merely because it is active.
        // With multiple historical versions and no unambiguous mapping, stop.
        var pinnedCredentialId = settlement.CashfreeCredentialId!.Value;
        await ValidateLinkedCredentialsAsync(hospitalId, settlement.Mode,
            settlement.SettlementId, pinnedCredentialId, cancellationToken);

        var credential = await _db.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == pinnedCredentialId &&
                x.HospitalId == hospitalId && x.MerchantType == "Hospital" &&
                x.Mode == settlement.Mode && x.IsVerified, cancellationToken);
        if (credential == null || !credential.HasStoredCredentials() ||
            !credential.MatchesHistoricalPayment(
                CashfreeMerchantCredential.MerchantTypeHospital, hospitalId, settlement.Mode))
            throw new InvalidOperationException("Verified historical Cashfree credential is unavailable.");

        // Fail closed until a verified Cashfree settlement report adapter is registered.
        var provider = _evidenceProvider ?? throw new InvalidOperationException(
            "Cashfree settlement evidence provider is not registered.");
        var report = await provider.FetchAsync(hospitalId, settlement.Mode,
            settlement.SettlementId, pinnedCredentialId, cancellationToken);
        if (!report.IsComplete || report.HospitalId != hospitalId ||
            report.Mode != settlement.Mode || report.CredentialId != pinnedCredentialId ||
            report.SettlementId != settlement.SettlementId || report.Currency != "INR" ||
            !report.IsPaidOut || report.NetAmount != settlement.Amount)
            throw new InvalidOperationException("Cashfree settlement report is incomplete or inconsistent.");
        var evidence = report.Lines ?? throw new InvalidOperationException(
            "Settlement report has no transaction collection.");

        // The report is fetched under the settlement-specific SQL application lock.
        // Do not accept a truncated or empty report as successful evidence.
        // The evidence provider must exhaust provider pagination.
        // Empty evidence is not proof that an amount-bearing settlement is reconciled.
        if (evidence.Count == 0)
            throw new InvalidOperationException("No transaction-level settlement evidence was returned.");
        // Bound SQL parameter counts and memory consumption. A larger payout
        // needs a staged/batched reconciliation workflow, never a partial match.
        if (evidence.Count > 1000)
            throw new InvalidOperationException("Settlement exceeds the supported reconciliation batch size; manual or staged reconciliation required.");
        if (evidence.Any(x => x == null || string.IsNullOrWhiteSpace(x.EntityType) ||
            string.IsNullOrWhiteSpace(x.EntityId) || x.EntityId.Length > 150 ||
            string.IsNullOrWhiteSpace(x.GatewayTransactionId) || x.GatewayTransactionId.Length > 150))
            throw new InvalidOperationException("Settlement contains invalid transaction identities.");

        var paymentIds = evidence
            .Where(x => x.EntityType.Equals("payment", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.EntityId).Distinct(StringComparer.Ordinal).ToArray();
        var refundIds = evidence
            .Where(x => x.EntityType.Equals("refund", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.EntityId).Distinct(StringComparer.Ordinal).ToArray();

        var paymentRows = await _db.HospitalPaymentTransactions
            .AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.Mode == settlement.Mode &&
                paymentIds.Contains(x.GatewayPaymentId))
            .ToListAsync(cancellationToken);
        var refundRows = await _db.HospitalPaymentRefunds
            .AsNoTracking()
            .Include(x => x.Transaction)
            .Where(x => x.HospitalId == hospitalId &&
                x.Provider == "Cashfree" && x.Mode == settlement.Mode &&
                x.CashfreeCredentialId == pinnedCredentialId &&
                refundIds.Contains(x.GatewayRefundId))
            .ToListAsync(cancellationToken);

        // A duplicated local gateway ID is ambiguous: never silently choose a row.
        if (paymentRows.GroupBy(x => x.GatewayPaymentId, StringComparer.Ordinal).Any(g => g.Count() > 1) ||
            refundRows.GroupBy(x => x.GatewayRefundId, StringComparer.Ordinal).Any(g => g.Count() > 1))
            throw new InvalidOperationException("Duplicate local gateway IDs require manual investigation.");

        var payments = paymentRows.ToDictionary(x => x.GatewayPaymentId, StringComparer.Ordinal);
        var refunds = refundRows.ToDictionary(x => x.GatewayRefundId, StringComparer.Ordinal);

        var matchedPayments = new List<(HospitalPaymentTransaction Payment,
            CashfreeSettlementEvidenceLine Evidence)>();
        var matchedRefunds = new List<(HospitalPaymentRefund Refund,
            CashfreeSettlementEvidenceLine Evidence)>();
        var problems = new List<string>();
        decimal providerNet = 0m;
        int unmatchedGatewayLines = 0;
        var seenEntries = new HashSet<string>(StringComparer.Ordinal);
        var seenTransactionIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in evidence)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line.EntityId) ||
                string.IsNullOrWhiteSpace(line.EntityType) ||
                string.IsNullOrWhiteSpace(line.GatewayTransactionId) ||
                !seenEntries.Add($"{line.EntityType.ToUpperInvariant()}:{line.EntityId}") ||
                !seenTransactionIds.Add(line.GatewayTransactionId))
            {
                unmatchedGatewayLines++;
                problems.Add("Duplicate or missing gateway transaction identity.");
                continue;
            }
            if (!string.Equals(line.SettlementId, settlement.SettlementId, StringComparison.Ordinal))
            {
                unmatchedGatewayLines++;
                problems.Add("Settlement identity mismatch.");
                continue;
            }
            if (!string.Equals(line.Currency, "INR", StringComparison.OrdinalIgnoreCase))
            {
                unmatchedGatewayLines++;
                problems.Add($"Unsupported currency for {line.EntityId}.");
                continue;
            }
            if (line.Amount < 0 || line.Debit < 0 || line.Credit < 0 ||
                (line.Debit > 0 && line.Credit > 0) ||
                (line.Debit == 0 && line.Credit == 0))
            {
                unmatchedGatewayLines++;
                problems.Add($"Invalid debit/credit amounts for {line.EntityId}.");
                continue;
            }
            if (line.Fee < 0 || line.Tax < 0 ||
                new[] { line.Amount, line.Debit, line.Credit, line.Fee, line.Tax }
                    .Any(x => decimal.Round(x, 2) != x))
            {
                unmatchedGatewayLines++;
                problems.Add($"Invalid charges for {line.EntityId}.");
                continue;
            }
            // Normalized evidence uses nonnegative INR amounts and debit/credit direction.
            // Unsupported rows remain Review rather than being silently ignored.
            var gross = line.Amount;
            var fees = line.Fee;
            var tax = line.Tax;
            providerNet += (line.Credit - line.Debit);

            if (line.EntityType.Equals("payment", StringComparison.OrdinalIgnoreCase))
            {
                if (!payments.TryGetValue(line.EntityId, out var payment) ||
                    !string.Equals(payment.Status, "Captured", StringComparison.OrdinalIgnoreCase) ||
                    gross <= 0m || gross - fees - tax != line.Credit || line.Debit != 0 || line.Credit <= 0 || payment.Amount != gross ||
                    (!string.IsNullOrWhiteSpace(payment.GatewaySettlementId) &&
                     !string.Equals(payment.GatewaySettlementId, settlement.SettlementId, StringComparison.Ordinal)))
                {
                    unmatchedGatewayLines++;
                    problems.Add($"Unmatched payment {line.EntityId}.");
                    continue;
                }
                matchedPayments.Add((payment, line));
            }
            else if (line.EntityType.Equals("refund", StringComparison.OrdinalIgnoreCase))
            {
                if (!refunds.TryGetValue(line.EntityId, out var refund) ||
                    refund.Transaction == null ||
                    refund.Transaction.HospitalId != hospitalId ||
                    refund.Transaction.Mode != settlement.Mode ||
                    refund.BillingId != refund.Transaction.BillingId ||
                    refund.Provider != "Cashfree" || refund.Mode != settlement.Mode ||
                    refund.CashfreeCredentialId != pinnedCredentialId ||
                    string.IsNullOrWhiteSpace(refund.CfRefundId) ||
                    refund.Currency != "INR" || !refund.CompletedAt.HasValue ||
                    refund.RefundRequiresManualReview ||
                    refund.GatewayOrderId != refund.Transaction.GatewayOrderId ||
                    refund.GatewayPaymentId != refund.Transaction.GatewayPaymentId ||
                    (!string.Equals(refund.Status, "Processed", StringComparison.OrdinalIgnoreCase) && refund.Status != "SUCCESS") ||
                    gross != refund.Amount || line.Debit != gross + fees + tax || line.Debit <= 0 || line.Credit != 0 ||
                    (!string.IsNullOrWhiteSpace(refund.GatewaySettlementId) &&
                     !string.Equals(refund.GatewaySettlementId, settlement.SettlementId, StringComparison.Ordinal)))
                {
                    unmatchedGatewayLines++;
                    problems.Add($"Unmatched refund {line.EntityId}.");
                    continue;
                }
                matchedRefunds.Add((refund, line));
            }
            else
            {
                unmatchedGatewayLines++;
                problems.Add($"Unsupported settlement entry type {line.EntityType}.");
            }
        }

        // Settlement summary semantics can differ across Cashfree accounts.
        // Do not assume gross/fee/tax fields are directly additive to the net payout.
        // Require a zero difference before automatic matching.
        // Gateway settlement summary amount is assumed to be net payout INR.
        // Do not enable the evidence flag until this assumption is verified.
        var difference = providerNet - settlement.Amount;
        if (difference != 0m)
            problems.Add($"Provider line net differs from payout by INR {difference:0.00}.");

        // We only persist per-payment settlement records if the full evidence agrees.
        // Unsupported adjustment entries and refunds require manual investigation.
        // A settlement summary alone cannot establish that all local transactions
        // were included; only gateway-provided membership is authoritative.
        // Do not claim a complete match if local-ledger coverage is unknown.
        // A verified settlement membership report is required to establish scope.
        var isMatched = problems.Count == 0;
        var now = DateTime.UtcNow;
        await using var tx = await _db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);
        var current = (await _db.HospitalGatewaySettlements
            .FromSqlInterpolated($"SELECT * FROM HospitalGatewaySettlements WHERE Id = {settlementRecordId} AND HospitalId = {hospitalId} FOR UPDATE")
            .ToListAsync(cancellationToken))
            .Single(x => x.Id == settlementRecordId &&
                x.HospitalId == hospitalId && x.Mode == settlement.Mode &&
                x.SettlementId == settlement.SettlementId);

        await _db.Entry(current).ReloadAsync(cancellationToken);

        // Guard again inside the serializable transaction. A separate code path
        // must not overwrite a settlement already finalized by an administrator.
        if (!string.Equals(current.ReconciliationStatus, "Pending", StringComparison.OrdinalIgnoreCase) ||
            current.RequiresManualReview || current.Amount != settlement.Amount ||
            current.Status != settlement.Status || current.RetryDisabled ||
            current.Provider != settlement.Provider || current.Mode != settlement.Mode ||
            current.SettlementId != settlement.SettlementId ||
            current.CashfreeCredentialId != pinnedCredentialId ||
            current.CfSettlementId != settlement.CfSettlementId ||
            current.ProviderMerchantAccountId != settlement.ProviderMerchantAccountId ||
            current.Currency != settlement.Currency || current.NetAmount != settlement.NetAmount ||
            current.Utr != settlement.Utr || current.SettledAt != settlement.SettledAt ||
            current.FeeAmount != settlement.FeeAmount || current.TaxAmount != settlement.TaxAmount ||
            current.UpdatedAtUtc != settlement.UpdatedAtUtc ||
            (current.NextReconciliationAttemptAtUtc.HasValue &&
             current.NextReconciliationAttemptAtUtc.Value > DateTime.UtcNow))
            throw new InvalidOperationException("Settlement eligibility changed before reconciliation was committed.");

        ValidateSettlementIdentity(current);
        EnsureLiveSettlementEnvironment();
        await ValidateLinkedCredentialsAsync(hospitalId, settlement.Mode,
            settlement.SettlementId, pinnedCredentialId, cancellationToken);
        var originalCredential = await _db.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == pinnedCredentialId &&
                x.HospitalId == hospitalId && x.MerchantType == "Hospital" &&
                x.Mode == settlement.Mode && x.IsVerified, cancellationToken);
        if (originalCredential == null || !originalCredential.HasStoredCredentials() ||
            !originalCredential.MatchesHistoricalPayment(
                CashfreeMerchantCredential.MerchantTypeHospital, hospitalId, settlement.Mode) ||
            originalCredential.EncryptedAppId != credential.EncryptedAppId ||
            originalCredential.EncryptedSecretKey != credential.EncryptedSecretKey)
            throw new InvalidOperationException("Original merchant credential changed during evidence retrieval.");

        // Revalidate local order identity and merchant pin inside the transaction.
        // QR-backed legacy records cannot be matched by this Cashfree order adapter.
        foreach (var payment in matchedPayments.Select(x => x.Payment)
            .Concat(matchedRefunds.Select(x => x.Refund.Transaction!)).DistinctBy(x => x.Id))
        {
            var fresh = await _db.HospitalPaymentTransactions.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == payment.Id && x.HospitalId == hospitalId,
                    cancellationToken);
            if (fresh == null || fresh.PaymentSource != "Order" ||
                fresh.HospitalPaymentQrId != null || fresh.HospitalPaymentOrderId == null ||
                fresh.Status != "Captured" || fresh.Amount != payment.Amount ||
                fresh.Mode != settlement.Mode || fresh.GatewayPaymentId != payment.GatewayPaymentId ||
                fresh.GatewayOrderId != payment.GatewayOrderId ||
                fresh.BillingId != payment.BillingId ||
                fresh.BillingPaymentTransactionId != payment.BillingPaymentTransactionId ||
                fresh.HospitalPaymentOrderId != payment.HospitalPaymentOrderId ||
                (matchedPayments.Any(x => x.Payment.Id == fresh.Id) &&
                 !string.IsNullOrWhiteSpace(fresh.GatewaySettlementId) &&
                 fresh.GatewaySettlementId != settlement.SettlementId))
                throw new InvalidOperationException("Payment source changed or requires manual review.");
            var order = await _db.HospitalPaymentOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == fresh.HospitalPaymentOrderId && x.HospitalId == hospitalId &&
                x.Mode == settlement.Mode && x.CashfreeCredentialId == pinnedCredentialId &&
                x.GatewayOrderId == fresh.GatewayOrderId && x.GatewayPaymentId == fresh.GatewayPaymentId &&
                x.BillingId == fresh.BillingId && x.Amount == fresh.Amount &&
                x.Currency == "INR" && x.Status == "Captured",
                cancellationToken);
            if (order == null)
                throw new InvalidOperationException("Original Cashfree order or merchant pin does not match.");
            var bill = await _db.Billings.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == fresh.BillingId && x.HospitalId == hospitalId, cancellationToken);
            var ledger = await _db.BillingPaymentTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == fresh.BillingPaymentTransactionId && x.HospitalId == hospitalId &&
                x.BillingId == fresh.BillingId, cancellationToken);
            // The original order and paid ledger preserve branch attribution.
            // A later bill branch change must not silently reattribute settlement revenue.
            if (bill == null || bill.PatientId != order.PatientId ||
                ledger == null || ledger.PaymentMethod != "Cashfree" || ledger.Status != "Paid" ||
                ledger.Amount != fresh.Amount || ledger.BranchId != order.BranchId ||
                ledger.ReferenceNumber != fresh.GatewayPaymentId)
                throw new InvalidOperationException("Original billing ledger does not match settlement evidence.");
        }
        foreach (var (refund, _) in matchedRefunds)
        {
            var fresh = await _db.HospitalPaymentRefunds.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == refund.Id && x.HospitalId == hospitalId, cancellationToken);
            if (fresh == null || fresh.Status != refund.Status || fresh.Amount != refund.Amount ||
                fresh.GatewayRefundId != refund.GatewayRefundId || fresh.CfRefundId != refund.CfRefundId ||
                fresh.Provider != "Cashfree" || fresh.Mode != settlement.Mode ||
                fresh.Currency != "INR" || !fresh.CompletedAt.HasValue ||
                fresh.RefundRequiresManualReview ||
                fresh.GatewayOrderId != refund.GatewayOrderId ||
                fresh.GatewayPaymentId != refund.GatewayPaymentId ||
                fresh.CashfreeCredentialId != pinnedCredentialId || fresh.BillingId != refund.BillingId ||
                fresh.HospitalPaymentTransactionId != refund.HospitalPaymentTransactionId ||
                (fresh.GatewaySettlementId != null && fresh.GatewaySettlementId != settlement.SettlementId))
                throw new InvalidOperationException("Refund changed during reconciliation.");
        }

        // Check all local rows explicitly linked to this payout. This is not
        // a full ledger audit: unlinked rows cannot be attributed by guesswork.
        var matchedPaymentIds = matchedPayments.Select(x => x.Payment.Id).ToArray();
        var matchedRefundIds = matchedRefunds.Select(x => x.Refund.Id).ToArray();
        var missingLocalPayments = await _db.HospitalPaymentTransactions.AsNoTracking()
            .CountAsync(x => x.HospitalId == hospitalId && x.Mode == settlement.Mode &&
                x.GatewaySettlementId == settlement.SettlementId &&
                !matchedPaymentIds.Contains(x.Id), cancellationToken);
        var missingLocalRefunds = await _db.HospitalPaymentRefunds.AsNoTracking()
            .CountAsync(x => x.HospitalId == hospitalId && x.Transaction.Mode == settlement.Mode &&
                x.GatewaySettlementId == settlement.SettlementId &&
                !matchedRefundIds.Contains(x.Id), cancellationToken);
        var unmatchedLocal = missingLocalPayments + missingLocalRefunds;
        isMatched = isMatched && unmatchedLocal == 0;

        if (current.ReconciliationAttemptCount < int.MaxValue)
            current.ReconciliationAttemptCount++;
        current.LastReconciliationAttemptAtUtc = now;
        current.GatewayEvidenceFetchedAtUtc = now;
        current.GatewayEvidenceComplete = report.IsComplete;
        current.GatewayEvidenceHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                    evidence.OrderBy(x => x.GatewayTransactionId, StringComparer.Ordinal).ToArray())));
        current.GatewayVerified = true;
        current.GatewayVerifiedAtUtc = now;
        current.LastGatewayCheckAtUtc = now;
        current.NetAmount = report.NetAmount;
        current.TotalCreditAmount = evidence.Sum(x => x.Credit);
        current.TotalDebitAmount = evidence.Sum(x => x.Debit);
        current.UnsupportedTransactionCount = evidence.Count(x =>
            !string.Equals(x.EntityType, "payment", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(x.EntityType, "refund", StringComparison.OrdinalIgnoreCase));
        // The adapter does not expose page count or independent bank proof.
        // Do not invent page counts or set PayoutVerified/MerchantIdentityVerified here.
        current.GatewayTransactionCount = evidence.Count;
        current.MatchedPaymentCount = matchedPayments.Count;
        current.MatchedRefundCount = matchedRefunds.Count;
        current.MatchedPaymentAmount = matchedPayments.Sum(x => x.Payment.Amount);
        current.MatchedRefundAmount = matchedRefunds.Sum(x => x.Refund.Amount);
        current.ExpectedNetAmount = providerNet;
        current.SettlementDifference = difference;
        current.UnmatchedGatewayTransactionCount = unmatchedGatewayLines;
        current.UnmatchedLocalTransactionCount = unmatchedLocal;
        current.UnmatchedTransactionCount = unmatchedGatewayLines + unmatchedLocal;
        if (unmatchedLocal > 0)
            problems.Add("Local transactions linked to this payout are missing from verified evidence.");
        current.RequiresManualReview = !isMatched;
        current.ReconciliationStatus = isMatched ? "Matched" : "Review";
        current.ReconciledAtUtc = isMatched ? now : null;
        current.UpdatedAtUtc = now;
        var problemSummary = string.Join(" ", problems.Take(8));
        current.ReconciliationNotes = problems.Count == 0 ?
            "Provider transaction matching only; independent bank credit is not established by this service." :
            problemSummary[..Math.Min(1000, problemSummary.Length)];

        if (isMatched)
        {
            foreach (var (payment, line) in matchedPayments)
            {
                var record = await _db.HospitalSettlementRecords.SingleOrDefaultAsync(x =>
                    x.HospitalId == hospitalId &&
                    x.SettlementId == settlement.SettlementId &&
                    x.Mode == settlement.Mode &&
                    x.HospitalPaymentTransactionId == payment.Id, cancellationToken);
                // A provider ledger entry must never be allocated to two local records.
                var conflictingRecord = await _db.HospitalSettlementRecords.AsNoTracking().AnyAsync(x =>
                    x.HospitalId == hospitalId && x.Mode == settlement.Mode &&
                    x.GatewaySettlementTransactionId == line.GatewayTransactionId &&
                    (x.SettlementId != settlement.SettlementId || x.HospitalPaymentTransactionId != payment.Id),
                    cancellationToken);
                if (conflictingRecord || (record != null &&
                    !string.IsNullOrEmpty(record.GatewaySettlementTransactionId) &&
                    record.GatewaySettlementTransactionId != line.GatewayTransactionId))
                    throw new InvalidOperationException("Settlement transaction identity conflicts with an existing record.");
                if (record == null)
                {
                    record = new HospitalSettlementRecord
                    {
                        HospitalId = hospitalId,
                        HospitalPaymentTransactionId = payment.Id,
                        SettlementId = settlement.SettlementId,
                        CreatedAt = now
                    };
                    _db.HospitalSettlementRecords.Add(record);
                }
                record.Mode = settlement.Mode;
                record.GatewayPaymentId = payment.GatewayPaymentId;
                record.GatewaySettlementTransactionId = line.GatewayTransactionId;
                record.GatewayTransactionType = line.EntityType;
                record.Currency = "INR";
                record.GrossAmount = line.Amount;
                record.FeeAmount = line.Fee;
                record.TaxAmount = line.Tax;
                record.NetAmount = line.Credit - line.Debit;
                record.ExpectedGrossAmount = payment.Amount;
                record.ExpectedNetAmount = record.NetAmount;
                record.GrossDifference = record.GrossAmount - payment.Amount;
                record.NetDifference = 0m;
                record.SettledAt = settlement.SettledAt;
                record.ReconciliationStatus = "Matched";
                record.ReconciledAtUtc = now;
                record.LastReconciliationAttemptAtUtc = now;
                if (record.ReconciliationAttemptCount < int.MaxValue)
                    record.ReconciliationAttemptCount++;
                record.RequiresManualReview = false;
                record.ReconciliationNotes = null;
                record.UpdatedAtUtc = now;

                var localPayment = await _db.HospitalPaymentTransactions.SingleAsync(
                    x => x.Id == payment.Id && x.HospitalId == hospitalId &&
                         x.Mode == settlement.Mode, cancellationToken);
                localPayment.GatewaySettlementId = settlement.SettlementId;
                localPayment.SettlementFeeAmount = record.FeeAmount;
                localPayment.SettlementTaxAmount = record.TaxAmount;
                localPayment.SettlementNetAmount = record.NetAmount;
                localPayment.SettlementReconciliationStatus = "Matched";
                localPayment.SettlementReconciledAtUtc = now;
                localPayment.GatewaySettledAtUtc = settlement.SettledAt;
                localPayment.SettlementReconciliationNotes = null;
            }

            foreach (var (refund, line) in matchedRefunds)
            {
                var localRefund = await _db.HospitalPaymentRefunds.SingleAsync(
                    x => x.Id == refund.Id && x.HospitalId == hospitalId,
                    cancellationToken);
                localRefund.GatewaySettlementId = settlement.SettlementId;
                localRefund.SettlementAdjustmentAmount = -line.Debit;
                localRefund.SettlementFeeAmount = line.Fee;
                localRefund.SettlementTaxAmount = line.Tax;
                localRefund.SettlementReconciliationStatus = "Matched";
                localRefund.SettlementReconciledAtUtc = now;
                localRefund.GatewaySettledAtUtc = settlement.SettledAt;
                localRefund.SettlementReconciliationNotes = null;
            }
        }

        if (!_configuration.GetValue<bool>("Payments:HospitalSettlementReconciliation:CashfreeEvidenceVerified"))
            throw new InvalidOperationException("Settlement reconciliation disabled during processing.");
        EnsureLiveSettlementEnvironment();
        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return new Result(current.Id, current.SettlementId,
            current.ReconciliationStatus, current.MatchedPaymentCount,
            current.MatchedRefundCount, current.UnmatchedTransactionCount,
            current.SettlementDifference, current.ReconciliationNotes);
    }

    private void EnsureLiveSettlementEnvironment()
    {
        if (!PaymentModePolicy.IsLiveSettlementEnvironmentAllowed(_configuration, _db, _environment))
            throw new InvalidOperationException("Actual settlement reconciliation is unavailable in the configured environment.");
    }

    private static void ValidateSettlementIdentity(HospitalGatewaySettlement settlement)
    {
        if (settlement.Provider != "Cashfree" || settlement.CashfreeCredentialId is null or <= 0 ||
            settlement.Mode != "Live" || settlement.Currency != "INR" ||
            string.IsNullOrWhiteSpace(settlement.SettlementId) ||
            settlement.CfSettlementId != settlement.SettlementId ||
            string.IsNullOrWhiteSpace(settlement.ProviderMerchantAccountId) ||
            string.IsNullOrWhiteSpace(settlement.Utr) || settlement.Amount <= 0m ||
            decimal.Round(settlement.Amount, 2) != settlement.Amount ||
            settlement.NetAmount != settlement.Amount)
            throw new InvalidOperationException("Settlement lacks an explicit, consistent Cashfree merchant mapping.");
    }

    private async Task ValidateLinkedCredentialsAsync(
        int hospitalId, string mode, string settlementId, int pinnedCredentialId, CancellationToken ct)
    {
        var linkedOrderIds = _db.HospitalPaymentTransactions.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.Mode == mode &&
                x.GatewaySettlementId == settlementId && x.HospitalPaymentOrderId.HasValue)
            .Select(x => x.HospitalPaymentOrderId);
        var refundOrderIds = _db.HospitalPaymentRefunds.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.Transaction.Mode == mode &&
                x.GatewaySettlementId == settlementId && x.Transaction.HospitalPaymentOrderId.HasValue)
            .Select(x => x.Transaction.HospitalPaymentOrderId);
        var linkedCredentials = await _db.HospitalPaymentOrders.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.Mode == mode &&
                (linkedOrderIds.Contains(x.Id) || refundOrderIds.Contains(x.Id)))
            .Select(x => x.CashfreeCredentialId).Distinct().Take(2).ToListAsync(ct);
        if (linkedCredentials.Any(x => x != pinnedCredentialId))
            throw new InvalidOperationException("Linked settlement transactions conflict with the pinned merchant credential.");
    }

}

// Internal normalized contract, NOT the Cashfree HTTP response schema.
// A provider must verify payout identity/status, exhaust pagination, and map
// all entries (including unsupported adjustments) without dropping any rows.
// EntityId for payment lines is cf_payment_id. For refund lines it is the
// merchant refund_id (not cf_refund_id); the adapter must resolve and verify
// the mapping using the original merchant before returning normalized evidence.
public interface ICashfreeSettlementEvidenceProvider
{
    Task<CashfreeSettlementEvidenceReport> FetchAsync(int hospitalId, string mode,
        string settlementId, int credentialId, CancellationToken cancellationToken);
}

public sealed record CashfreeSettlementEvidenceReport(int HospitalId, string Mode,
    int CredentialId, string SettlementId, string Currency, decimal NetAmount,
    bool IsPaidOut, bool IsComplete, IReadOnlyList<CashfreeSettlementEvidenceLine> Lines);

public sealed record CashfreeSettlementEvidenceLine(string SettlementId, string EntityType,
    string EntityId, string GatewayTransactionId, string Currency, decimal Amount,
    decimal Debit, decimal Credit, decimal Fee, decimal Tax);
