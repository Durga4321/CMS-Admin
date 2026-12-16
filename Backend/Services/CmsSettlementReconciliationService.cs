using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// CMS owner only. This preview never writes a settlement allocation or
// changes purchase, refund, dispute, bank or accounting state.
public sealed class CmsSettlementReconciliationService
{
    private readonly AppDbContext _db;
    private readonly CashfreeSettlementGatewayService _gateway;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CmsSettlementReconciliationService> _logger;
    private readonly IHostEnvironment? _environment;

    public CmsSettlementReconciliationService(AppDbContext db,
        CashfreeSettlementGatewayService gateway, IConfiguration configuration,
        ILogger<CmsSettlementReconciliationService> logger,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _configuration = configuration;
        _logger = logger;
        _environment = environment;
    }

    public sealed record Result(string Status, string Message, object? Data = null);

    private bool Enabled() =>
        _configuration.GetValue<bool>("Payments:SettlementSync:Enabled") &&
        _configuration.GetValue<bool>("Payments:SettlementSync:CashfreeSummaryVerified") &&
        _configuration.GetValue<bool>("Payments:CmsSettlementReconciliation:CashfreeEvidenceVerified");

    // Actual bank settlement previews are Live-only.
    private bool IsLiveSettlementEnvironment(string? mode) =>
        string.Equals(mode, PaymentModePolicy.LiveMode, StringComparison.Ordinal) &&
        PaymentModePolicy.IsLiveSettlementEnvironmentAllowed(_configuration, _db, _environment);

    private static bool ValidMoney(decimal amount) =>
        amount >= 0m && decimal.Round(amount, 2) == amount;

    private static bool ValidId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 150 &&
        value == value.Trim() && !value.Any(char.IsControl);

    private static bool HasVerifiedCapture(SubscriptionPurchase purchase) =>
        purchase.CashfreeCredentialId is > 0 &&
        !purchase.RazorpayCredentialId.HasValue &&
        purchase.PaymentIdempotencyKey.HasValue &&
        purchase.PaymentIdempotencyKey.Value != Guid.Empty &&
        purchase.IsGatewayPaymentVerified && purchase.GatewayVerifiedAt.HasValue &&
        purchase.PaidAt.HasValue &&
        purchase.PaymentStatus is ("Paid" or "Refunded" or "PartiallyRefunded") &&
        ValidId(purchase.GatewayOrderId) && ValidId(purchase.CfOrderId) &&
        ValidId(purchase.GatewayPaymentId) &&
        purchase.Amount > 0m && ValidMoney(purchase.Amount);

    public async Task<Result> ReconcileAsync(long settlementRecordId,
        CancellationToken ct = default)
    {
        if (settlementRecordId <= 0)
            return new("InvalidRequest", "Valid settlement record ID required.");

        var settlement = await _db.CmsGatewaySettlements.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == settlementRecordId, ct);
        if (settlement == null)
            return new("NotFound", "CMS settlement not found.");
        if (settlement.Provider != "Cashfree" || !IsLiveSettlementEnvironment(settlement.Mode) ||
            settlement.Currency != "INR" || settlement.CashfreeCredentialId is null or <= 0 ||
            settlement.Status != "processed" || settlement.Amount <= 0m ||
            settlement.RetryDisabled || !ValidId(settlement.Utr) ||
            !ValidId(settlement.SettlementId) || settlement.CfSettlementId != settlement.SettlementId ||
            !ValidId(settlement.ProviderMerchantAccountId) ||
            settlement.NetAmount != settlement.Amount ||
            !ValidMoney(settlement.Amount) || !ValidMoney(settlement.FeeAmount) ||
            !ValidMoney(settlement.TaxAmount))
            return new("ReviewRequired", "Original CMS settlement is not eligible for preview.");
        if (!Enabled())
            return new("IntegrationPending", "CMS Cashfree evidence retrieval is disabled.");

        try
        {
            var credential = await _db.CashfreeMerchantCredentials.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == settlement.CashfreeCredentialId, ct);
            if (credential == null || !credential.IsVerified ||
                !credential.MatchesHistoricalCmsPayment(settlement.Mode))
                return new("ReviewRequired", "Original verified CMS merchant credential is unavailable.");

            var report = await _gateway.FetchCmsEvidenceAsync(settlementRecordId, ct);
            if (report.SettlementRecordId != settlementRecordId ||
                report.Mode != settlement.Mode || report.CredentialId != settlement.CashfreeCredentialId ||
                report.SettlementId != settlement.SettlementId || report.Utr != settlement.Utr ||
                report.MerchantAccountId != settlement.ProviderMerchantAccountId ||
                report.PayoutAmount != settlement.Amount || report.FeeAmount != settlement.FeeAmount ||
                report.TaxAmount != settlement.TaxAmount || report.Lines.Count is < 1 or > 10000)
                return new("ReviewRequired", "Settlement report identity or amounts differ.");

            var seenEvents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenEntities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reasons = new HashSet<string>(StringComparer.Ordinal);
            int paymentCandidates = 0, refundCandidates = 0, unmatched = 0, unsupported = 0;
            decimal paymentAmount = 0m, refundAmount = 0m, credits = 0m, debits = 0m;
            foreach (var line in report.Lines)
            {
                ct.ThrowIfCancellationRequested();
                if (line.SettlementId != report.SettlementId || line.Currency != "INR" ||
                    !ValidId(line.GatewayTransactionId) ||
                    !ValidId(line.EntityId) ||
                    !seenEvents.Add(line.GatewayTransactionId) ||
                    new[] { line.Amount, line.Debit, line.Credit, line.Fee, line.Tax }
                        .Any(x => x < 0m || decimal.Round(x, 2) != x) ||
                    (line.Credit > 0m && line.Debit > 0m))
                    return new("ReviewRequired", "Invalid or duplicate settlement event.");
                credits += line.Credit;
                debits += line.Debit;
                if (line.EntityType is not ("payment" or "refund"))
                {
                    unsupported++;
                    reasons.Add("Unsupported settlement event requires independent review.");
                    continue;
                }
                if (!seenEntities.Add(line.EntityType + ":" + line.EntityId))
                {
                    unmatched++;
                    reasons.Add("Repeated payment or refund identity in settlement.");
                    continue;
                }
                if (line.EntityType == "payment")
                {
                    var purchases = await _db.SubscriptionPurchases.AsNoTracking()
                        .Where(x => x.GatewayPaymentId == line.EntityId && x.GatewayMode == report.Mode &&
                            x.CashfreeCredentialId.HasValue).Take(2).ToListAsync(ct);
                    if (purchases.Count != 1 || purchases[0].CashfreeCredentialId != report.CredentialId ||
                        purchases[0].GatewayMode != report.Mode || purchases[0].GatewayPaymentId != line.EntityId ||
                        !HasVerifiedCapture(purchases[0]) || purchases[0].Amount != line.Amount ||
                        line.Amount <= 0m || line.Debit != 0m || line.Credit <= 0m)
                    {
                        unmatched++;
                        reasons.Add("Payment does not uniquely match a verified CMS purchase.");
                        continue;
                    }
                    var purchase = purchases[0];
                    if (await _db.CmsSubscriptionSettlementRecords.AsNoTracking().AnyAsync(x =>
                        (x.SubscriptionPurchaseId == purchase.Id || x.GatewayPaymentId == line.EntityId) &&
                        (x.SettlementId != report.SettlementId || x.Mode != report.Mode), ct))
                    {
                        unmatched++;
                        reasons.Add("Payment has a conflicting prior settlement allocation.");
                        continue;
                    }
                    paymentCandidates++;
                    paymentAmount += line.Amount;
                }
                else
                {
                    var refunds = await _db.CmsSubscriptionRefunds.AsNoTracking()
                        .Where(x => x.GatewayRefundId == line.EntityId && x.Mode == report.Mode).Take(2).ToListAsync(ct);
                    if (refunds.Count != 1 || refunds[0].GatewayRefundId != line.EntityId ||
                        refunds[0].Mode != report.Mode || refunds[0].Status != "processed" ||
                        !refunds[0].CompletedAt.HasValue || refunds[0].Amount != line.Amount ||
                        line.Amount <= 0m || line.Credit != 0m || line.Debit <= 0m)
                    {
                        unmatched++;
                        reasons.Add("Refund does not uniquely match a processed CMS refund.");
                        continue;
                    }
                    var refund = refunds[0];
                    var purchase = await _db.SubscriptionPurchases.AsNoTracking()
                        .SingleOrDefaultAsync(x => x.Id == refund.SubscriptionPurchaseId, ct);
                    if (purchase == null || purchase.CashfreeCredentialId != report.CredentialId ||
                        purchase.GatewayMode != report.Mode || !HasVerifiedCapture(purchase) ||
                        purchase.GatewayPaymentId != refund.GatewayPaymentId || purchase.Amount < refund.Amount ||
                        purchase.HospitalId != refund.HospitalId)
                    {
                        unmatched++;
                        reasons.Add("Refund original CMS purchase identity does not match.");
                        continue;
                    }
                    var processedTotal = await _db.CmsSubscriptionRefunds.AsNoTracking()
                        .Where(x => x.SubscriptionPurchaseId == purchase.Id &&
                            x.Mode == report.Mode && x.Status == "processed")
                        .SumAsync(x => x.Amount, ct);
                    if (processedTotal > purchase.Amount)
                    {
                        unmatched++;
                        reasons.Add("Total processed refunds exceed the original verified payment.");
                        continue;
                    }
                    refundCandidates++;
                    refundAmount += line.Amount;
                }
            }

            // These are normalized gateway event net amounts, not gross revenue.
            // Do not subtract fees/taxes again or infer unsupported event semantics.
            var observedNet = credits - debits;
            var difference = report.PayoutAmount - observedNet;
            if (difference != 0m) reasons.Add("Reported event net differs from payout.");
            reasons.Add("Independent event attribution, completeness and durable allocation verification remain pending.");
            var current = await _db.CmsGatewaySettlements.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == settlementRecordId, ct);
            var currentCredential = await _db.CashfreeMerchantCredentials.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == credential.Id, ct);
            if (!Enabled() || !IsLiveSettlementEnvironment(settlement.Mode) ||
                currentCredential == null || !currentCredential.IsVerified ||
                !currentCredential.MatchesHistoricalCmsPayment(settlement.Mode) ||
                currentCredential.EncryptedAppId != credential.EncryptedAppId ||
                currentCredential.EncryptedSecretKey != credential.EncryptedSecretKey ||
                current == null || !current.RowVersion.SequenceEqual(settlement.RowVersion))
                return new("ReviewRequired", "Settlement or configuration changed; retry preview.");

            return new("ReviewRequired", "Read-only settlement candidate preview completed.", new
            {
                paymentDomain = "CMS_SUBSCRIPTIONS",
                settlementRecordId,
                report.Mode,
                report.SettlementId,
                report.EvidenceFetchedAtUtc,
                gatewayEventCount = report.Lines.Count,
                paymentCandidates,
                refundCandidates,
                candidatePaymentAmount = paymentAmount,
                candidateRefundAmount = refundAmount,
                unmatchedEventCount = unmatched,
                unsupportedEventCount = unsupported,
                reportedPayout = report.PayoutAmount,
                reportedFee = report.FeeAmount,
                reportedTax = report.TaxAmount,
                observedEventCredits = credits,
                observedEventDebits = debits,
                observedEventNet = observedNet,
                diagnosticPayoutDifference = difference,
                reviewReasons = reasons.OrderBy(x => x).ToArray(),
                transactionMatchingVerified = false,
                bankCreditVerified = false,
                financialPostingEnabled = false,
                databaseChangesApplied = false
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // Do not log gateway payloads, credentials or customer data.
            _logger.LogWarning("CMS settlement preview failed. RecordId={RecordId}, ErrorType={ErrorType}",
                settlementRecordId, ex.GetType().Name);
            return new("GatewayUnavailable", "Settlement evidence could not be confirmed. No financial changes made.");
        }
    }
}
