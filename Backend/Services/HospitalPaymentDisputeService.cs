using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// Caller must authorize Hospital Admin access. Persist verified dispute evidence only;
// financial outcomes and gateway mutations require separate reconciliation.
public sealed class HospitalPaymentDisputeService
{
    private readonly AppDbContext _db;
    private readonly HospitalCashfreeGatewayService _gateway;
    private readonly HospitalPaymentDisputeActionService _actions;
    private readonly ILogger<HospitalPaymentDisputeService> _logger;

    public HospitalPaymentDisputeService(AppDbContext db,
        HospitalCashfreeGatewayService gateway, ILogger<HospitalPaymentDisputeService> logger,
        HospitalPaymentDisputeActionService actions)
    {
        _db = db;
        _gateway = gateway;
        _logger = logger;
        _actions = actions;
    }

    public sealed record DisputeResult(string Status, string Message,
        long? DisputeId = null, object? Data = null);
    private sealed record DisputeContext(HospitalPaymentDispute Dispute,
        HospitalPaymentTransaction Payment, HospitalPaymentOrder Order);

    private static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 150 && System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[A-Za-z0-9_-]+\z");
    private static string? Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() :
              v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;

    private static object View(HospitalPaymentDispute d) => new
    {
        d.Id,
        d.HospitalId,
        d.BranchId,
        d.BillingId,
        d.HospitalPaymentTransactionId,
        d.Provider,
        d.Mode,
        d.GatewayDisputeId,
        d.GatewayPaymentId,
        d.GatewayOrderId,
        d.Amount,
        d.Currency,
        d.Reason,
        d.ReasonCode,
        d.ReasonDescription,
        d.DisputeType,
        d.DisputeStage,
        d.Status,
        d.GatewayStatus,
        d.EvidenceDueBy,
        d.EvidenceSubmittedAtUtc,
        d.ContestedAtUtc,
        d.AcceptedAtUtc,
        d.ChargebackAmount,
        d.ReversedAmount,
        d.FinancialImpactApplied,
        d.FinancialImpactAmount,
        d.FinancialReversalApplied,
        d.SettlementReconciliationStatus,
        d.RequiresManualReview,
        d.Resolution,
        d.IsOpen,
        d.IsClosed,
        d.IsWon,
        d.IsLost,
        d.IsEvidenceDeadlineExpired,
        localCanSubmitEvidence = d.CanSubmitEvidence,
        localCanContest = d.CanContest,
        localCanAccept = d.CanAccept,
        gatewayActionsEnabled = false,
        gatewayActionRequiresManualDashboard = true,
        evidenceDeadlineKnown = d.EvidenceDueBy != null,
        d.LastGatewayCheckAtUtc,
        d.GatewayDisputeVerified,
        d.GatewayDisputeVerifiedAtUtc,
        d.GatewayVerificationStatus,
        d.LastRequestedAction,
        d.LastActionStatus,
        d.LastActionRequestedAtUtc,
        d.LastActionCompletedAtUtc,
        d.CreatedAt,
        d.UpdatedAt,
        d.ClosedAt
    };

    public async Task<DisputeResult> GetDisputesAsync(int hospitalId, string? status = null,
        int page = 1, int pageSize = 50, CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100 || status?.Length > 40)
            return new("Invalid", "Invalid pagination or status.");
        status = status?.Trim();
        var query = _db.HospitalPaymentDisputes.AsNoTracking().Where(x => x.HospitalId == hospitalId);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new("Success", "Disputes retrieved.", Data: new
        {
            hospitalId,
            page,
            pageSize,
            total,
            totalPages = (int)Math.Ceiling(total / (double)pageSize),
            disputes = rows.Select(View).ToArray()
        });
    }

    private Task<HospitalPaymentDispute?> FindAsync(int hospitalId, long disputeId, CancellationToken ct) =>
        _db.HospitalPaymentDisputes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == disputeId && x.HospitalId == hospitalId, ct);

    public async Task<DisputeResult> GetDisputeAsync(int hospitalId, long disputeId,
        CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (disputeId <= 0) return new("Invalid", "Valid dispute ID required.");
        var d = await FindAsync(hospitalId, disputeId, cancellationToken);
        return d == null ? new("NotFound", "Dispute not found.") : new("Success", "Dispute retrieved.", d.Id, View(d));
    }

    private async Task<DisputeContext?> LoadContextAsync(HospitalPaymentDispute d, CancellationToken ct)
    {
        if (d.Provider != "Cashfree" || d.CashfreeCredentialId is null or <= 0 ||
            d.Mode is not ("Test" or "Live") || d.Currency != "INR" || d.Amount <= 0m ||
            decimal.Round(d.Amount, 2) != d.Amount || !ValidId(d.GatewayDisputeId) || !ValidId(d.GatewayPaymentId)) return null;
        var p = await _db.HospitalPaymentTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == d.HospitalPaymentTransactionId && x.HospitalId == d.HospitalId, ct);
        if (p == null || p.Status != "Captured" || p.PaymentSource != "Order" || p.HospitalPaymentQrId.HasValue ||
            !p.HospitalPaymentOrderId.HasValue || p.Amount < d.Amount || p.Mode != d.Mode ||
            p.GatewayPaymentId != d.GatewayPaymentId || !ValidId(p.GatewayOrderId) ||
            (d.BillingId.HasValue && d.BillingId != p.BillingId) ||
            (d.HospitalPaymentOrderId.HasValue && d.HospitalPaymentOrderId != p.HospitalPaymentOrderId) ||
            (d.GatewayOrderId != null && d.GatewayOrderId != p.GatewayOrderId)) return null;
        var o = await _db.HospitalPaymentOrders.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == p.HospitalPaymentOrderId && x.HospitalId == d.HospitalId, ct);
        if (o == null || o.Status != "Captured" || o.BillingId != p.BillingId || o.Amount != p.Amount ||
            o.Currency != "INR" || o.Mode != p.Mode || o.CashfreeCredentialId != d.CashfreeCredentialId ||
            o.GatewayOrderId != p.GatewayOrderId || o.GatewayPaymentId != p.GatewayPaymentId ||
            (d.BranchId.HasValue && d.BranchId != o.BranchId)) return null;
        var bill = await _db.Billings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == p.BillingId && x.HospitalId == d.HospitalId, ct);
        if (bill == null || bill.BranchId != o.BranchId || bill.PatientId != o.PatientId) return null;
        var ledger = await _db.BillingPaymentTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == p.BillingPaymentTransactionId && x.HospitalId == d.HospitalId && x.BillingId == p.BillingId, ct);
        if (ledger == null || ledger.PaymentMethod != "Cashfree" || ledger.Status != "Paid" ||
            ledger.Amount != p.Amount || ledger.BranchId != o.BranchId || ledger.ReferenceNumber != p.GatewayPaymentId) return null;
        var credential = await _db.CashfreeMerchantCredentials.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == d.CashfreeCredentialId && x.HospitalId == d.HospitalId && x.MerchantType == "Hospital" && x.Mode == d.Mode && x.IsVerified, ct);
        if (credential == null || !credential.HasStoredCredentials() || !credential.MatchesMerchant("Hospital", d.HospitalId, d.Mode!)) return null;
        return new(d, p, o);
    }

    private Task<bool> VerifyAsync(DisputeContext c, CancellationToken ct) =>
        _gateway.VerifyCapturedOrderPaymentAsync(c.Dispute.HospitalId, c.Order.Mode, c.Order.GatewayOrderId!,
            c.Payment.GatewayPaymentId!, c.Payment.Amount, c.Order.CashfreeCredentialId!.Value, ct);

    public async Task<DisputeResult> VerifyOriginalPaymentAsync(int hospitalId, long disputeId,
        CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (disputeId <= 0) return new("Invalid", "Valid dispute ID required.");
        try
        {
            var d = await FindAsync(hospitalId, disputeId, cancellationToken);
            if (d == null) return new("NotFound", "Dispute not found.");
            var c = await LoadContextAsync(d, cancellationToken);
            if (c == null || !await VerifyAsync(c, cancellationToken))
                return new("ReviewRequired", "Original payment or ledger could not be verified.", disputeId);
            return new("PaymentVerified", "Original captured payment verified, not the dispute outcome.", disputeId,
                new { paymentVerified = true, disputeVerified = false, originalPaymentAmount = c.Payment.Amount, disputeAmount = d.Amount });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("Dispute verification failed. Hospital={HospitalId}, Dispute={DisputeId}, ErrorType={ErrorType}", hospitalId, disputeId, ex.GetType().Name);
            return new("GatewayUnavailable", "Verification unavailable.", disputeId);
        }
    }

    // Shared strict identity validation. The existing adapter's response contract
    // remains provisional; do not infer missing identity or treat a status as a debit.
    private static bool TryReadMatchingDispute(JsonElement remote, DisputeContext c,
        out string status)
    {
        status = string.Empty;
        var d = c.Dispute;
        if (remote.ValueKind != JsonValueKind.Object ||
            Text(remote, "dispute_id") != d.GatewayDisputeId ||
            Text(remote, "cf_payment_id") != d.GatewayPaymentId ||
            Text(remote, "order_id") != c.Order.GatewayOrderId ||
            Text(remote, "dispute_currency") != d.Currency ||
            !remote.TryGetProperty("dispute_amount", out var amount) ||
            amount.ValueKind != JsonValueKind.Number ||
            !amount.TryGetDecimal(out var value) || value != d.Amount)
            return false;
        var observed = Text(remote, "dispute_status");
        if (string.IsNullOrWhiteSpace(observed) || observed.Length > 100 ||
            observed != observed.Trim()) return false;
        status = observed;
        return true;
    }

    private static bool SameActionSnapshot(HospitalPaymentDispute a, HospitalPaymentDispute b) =>
        a.RowVersion.SequenceEqual(b.RowVersion) &&
        a.Id == b.Id && a.HospitalId == b.HospitalId &&
        a.Provider == b.Provider && a.Mode == b.Mode &&
        a.CashfreeCredentialId == b.CashfreeCredentialId &&
        a.HospitalPaymentTransactionId == b.HospitalPaymentTransactionId &&
        a.HospitalPaymentOrderId == b.HospitalPaymentOrderId &&
        a.BillingId == b.BillingId && a.BranchId == b.BranchId &&
        a.GatewayDisputeId == b.GatewayDisputeId && a.GatewayPaymentId == b.GatewayPaymentId &&
        a.GatewayOrderId == b.GatewayOrderId && a.Currency == b.Currency && a.Amount == b.Amount &&
        a.Status == b.Status && a.GatewayStatus == b.GatewayStatus &&
        a.EvidenceDueBy == b.EvidenceDueBy && a.UpdatedAt == b.UpdatedAt &&
        a.RequiresManualReview == b.RequiresManualReview &&
        a.LastActionIdempotencyKey == b.LastActionIdempotencyKey &&
        a.LastActionStatus == b.LastActionStatus;

    // New: fetch remote dispute evidence using the pinned original merchant.
    // Fail closed on unrecognized response formats. Field names below are provisional
    // until validated against a real Cashfree response. Never apply money here.
    public async Task<DisputeResult> ReconcileAsync(int hospitalId, long disputeId,
        CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (disputeId <= 0) return new("Invalid", "Valid dispute ID required.");
        var ct = cancellationToken;
        try
        {
            var d = await FindAsync(hospitalId, disputeId, ct);
            if (d == null) return new("NotFound", "Dispute not found.");
            var c = await LoadContextAsync(d, ct);
            if (c == null || !await VerifyAsync(c, ct))
                return new("ReviewRequired", "Original payment mapping could not be verified.", disputeId);
            var remote = await _gateway.FetchDisputeAsync(hospitalId, c.Order.Mode,
                d.GatewayDisputeId, c.Order.CashfreeCredentialId!.Value, ct);
            if (!TryReadMatchingDispute(remote, c, out var status))
                return new("ReviewRequired", "Remote dispute schema or identity mismatch. No changes made.", disputeId);
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var current = await _db.HospitalPaymentDisputes.SingleOrDefaultAsync(x => x.Id == disputeId && x.HospitalId == hospitalId, ct);
            if (current == null || !SameActionSnapshot(current, d) ||
                await LoadContextAsync(current, ct) == null)
                return new("ReviewRequired", "Dispute changed during verification.", disputeId);
            var checkedAt = DateTime.UtcNow;
            if (current.GatewayStatus != status)
                current.LastGatewayStatusChangedAtUtc = checkedAt;
            current.GatewayStatus = status;
            current.GatewayDisputeVerified = true;
            current.GatewayDisputeVerifiedAtUtc = checkedAt;
            current.GatewayVerificationStatus = "IdentityVerified";
            current.LastGatewayCheckAtUtc = checkedAt;
            current.UpdatedAt = DateTime.UtcNow;
            await LinkInboxAsync(current, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new("RemoteEvidenceRetrieved", "Verified gateway status stored; financial outcome requires review.", disputeId,
                new
                {
                    paymentVerified = true,
                    gatewayStatus = status,
                    localStatus = d.Status,
                    amount = d.Amount,
                    currency = d.Currency,
                    financialImpactChanged = false,
                    localStatusChanged = false
                });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("Dispute lookup failed. Hospital={HospitalId}, Dispute={DisputeId}, ErrorType={ErrorType}", hospitalId, disputeId, ex.GetType().Name);
            return new("GatewayUnavailable", "Remote dispute lookup unavailable. No changes made.", disputeId);
        }
        finally { _db.ChangeTracker.Clear(); }
    }

    public async Task<DisputeResult> ValidateActionAsync(int hospitalId, long disputeId, string action,
        CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (disputeId <= 0 || action is not ("Accept" or "Contest" or "SubmitEvidence")) return new("Invalid", "Invalid action or dispute ID.");
        var d = await FindAsync(hospitalId, disputeId, cancellationToken);
        if (d == null) return new("NotFound", "Dispute not found.");
        if (d.IsClosed || d.RequiresManualReview || d.IsActionPending || d.IsEvidenceDeadlineExpired)
            return new("ReviewRequired", "Dispute is closed, overdue or requires review.", disputeId);
        var eligible = action switch { "Accept" => d.CanAccept, "Contest" => d.CanContest, _ => d.CanSubmitEvidence };
        if (!eligible) return new("Conflict", "Dispute is not locally eligible.", disputeId);
        try
        {
            var c = await LoadContextAsync(d, cancellationToken);
            if (c == null || !await VerifyAsync(c, cancellationToken))
                return new("ReviewRequired", "Original payment or ledger could not be verified.", disputeId);
            var remote = await _gateway.FetchDisputeAsync(hospitalId, c.Order.Mode,
                d.GatewayDisputeId, c.Order.CashfreeCredentialId!.Value, cancellationToken);
            if (!TryReadMatchingDispute(remote, c, out var gatewayStatus))
                return new("ReviewRequired", "Remote dispute identity or schema could not be verified.", disputeId);
            var current = await FindAsync(hospitalId, disputeId, cancellationToken);
            if (current == null || !SameActionSnapshot(current, d) ||
                current.IsClosed || current.RequiresManualReview || current.IsActionPending ||
                current.IsEvidenceDeadlineExpired || await LoadContextAsync(current, cancellationToken) == null)
                return new("ReviewRequired", "Dispute changed during action validation.", disputeId);
            // This is identity preflight only. Remote status eligibility and the
            // evidence deadline contract must be verified before gateway writes.
            return new("LocallyEligible", "Original payment and remote dispute identity verified; gateway actions remain disabled.", disputeId,
                new
                {
                    action,
                    gatewayDisputeVerified = true,
                    gatewayStatus,
                    evidenceDeadlineKnown = current.EvidenceDueBy != null,
                    gatewayActionEligibilityVerified = false,
                    gatewayActionPerformed = false
                });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("Dispute action preflight failed. Hospital={HospitalId}, Dispute={DisputeId}, ErrorType={ErrorType}",
                hospitalId, disputeId, ex.GetType().Name);
            return new("GatewayUnavailable", "Dispute preflight unavailable; no gateway action performed.", disputeId);
        }
    }

    public Task<DisputeResult> AcceptAsync(int hospitalId, long disputeId, int? userId,
        string? reason, string idempotencyKey, CancellationToken cancellationToken = default) =>
        TrackBlockedActionAsync(hospitalId, disputeId, userId, reason, idempotencyKey,
            "Accept", cancellationToken);

    public Task<DisputeResult> ContestAsync(int hospitalId, long disputeId, int? userId,
        string? reason, string idempotencyKey, CancellationToken cancellationToken = default) =>
        TrackBlockedActionAsync(hospitalId, disputeId, userId, reason, idempotencyKey,
            "Contest", cancellationToken);

    // Route all action requests through durable history. The callback performs
    // the existing independent payment and dispute identity preflight.
    // The action service never executes a gateway mutation at this stage.
    private Task<DisputeResult> TrackBlockedActionAsync(int hospitalId, long disputeId,
        int? userId, string? reason, string key, string action, CancellationToken ct)
    {
        if (hospitalId <= 0 || userId is null or <= 0)
            return Task.FromResult(new DisputeResult("Forbidden", "Hospital and authenticated operator required."));
        return _actions.RecordBlockedAsync(hospitalId, disputeId, userId.Value,
            action, key, reason, ValidateActionAsync, ct);
    }

    // Hospital Admin authorization is enforced by the calling controller.
    public Task<DisputeResult> GetActionHistoryAsync(int hospitalId, long disputeId,
        int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        _actions.GetHistoryAsync(hospitalId, disputeId, page, pageSize, ct);

    // Read-only exposure review. A disputed amount is not proof of a bank debit.
    public async Task<DisputeResult> ReviewFinancialExposureAsync(int hospitalId, long disputeId,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (disputeId <= 0) return new("Invalid", "Valid dispute ID required.");
        var verification = await VerifyOriginalPaymentAsync(hospitalId, disputeId, ct);
        if (verification.Status != "PaymentVerified") return verification;
        var d = await FindAsync(hospitalId, disputeId, ct);
        if (d == null) return new("NotFound", "Dispute not found.");
        var c = await LoadContextAsync(d, ct);
        if (c == null) return new("ReviewRequired", "Original payment mapping changed.", disputeId);
        var refunds = await _db.HospitalPaymentRefunds.AsNoTracking().Where(x =>
            x.HospitalId == hospitalId && x.HospitalPaymentTransactionId == c.Payment.Id &&
            (x.Status == "processed" || x.Status == "SUCCESS"))
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        var otherDisputes = await _db.HospitalPaymentDisputes.AsNoTracking().Where(x =>
            x.HospitalId == hospitalId && x.HospitalPaymentTransactionId == c.Payment.Id &&
            x.Id != d.Id && x.Status != "Won")
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        return new("RemoteEvidenceRetrieved", "Exposure estimate only; independent settlement evidence is required.",
            disputeId, new
            {
                originalPaymentAmount = c.Payment.Amount,
                processedRefunds = refunds,
                otherDisputedAmount = otherDisputes,
                currentDisputeAmount = d.Amount,
                potentialOverlap = refunds + otherDisputes + d.Amount > c.Payment.Amount,
                financialImpactChanged = false
            });
    }

    // Explicit discovery for an already allocated payment. The caller must
    // authorize hospital ownership; webhook callers must verify the raw signature.
    public async Task<DisputeResult> DiscoverAsync(int hospitalId, long transactionId,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (transactionId <= 0) return new("Invalid", "Valid transaction ID required.");
        try
        {
            var p = await _db.HospitalPaymentTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == transactionId && x.HospitalId == hospitalId, ct);
            if (p == null) return new("NotFound", "Payment not found.");
            if (p.Status != "Captured" || p.PaymentSource != "Order" || p.HospitalPaymentQrId.HasValue ||
                !p.HospitalPaymentOrderId.HasValue || !ValidId(p.GatewayPaymentId))
                return new("ReviewRequired", "Payment is not eligible for Cashfree dispute discovery.");
            var o = await _db.HospitalPaymentOrders.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == p.HospitalPaymentOrderId && x.HospitalId == hospitalId, ct);
            if (o == null || o.CashfreeCredentialId is null or <= 0 || o.Mode != p.Mode ||
                !ValidId(o.GatewayOrderId) || o.GatewayPaymentId != p.GatewayPaymentId)
                return new("ReviewRequired", "Original order mapping is inconsistent.");
            var probe = new HospitalPaymentDispute
            {
                HospitalId = hospitalId,
                HospitalPaymentTransactionId = p.Id,
                HospitalPaymentOrderId = o.Id,
                BillingId = p.BillingId,
                BranchId = o.BranchId,
                Provider = "Cashfree",
                Mode = o.Mode,
                CashfreeCredentialId = o.CashfreeCredentialId,
                GatewayDisputeId = "discovery",
                GatewayPaymentId = p.GatewayPaymentId!,
                GatewayOrderId = o.GatewayOrderId,
                Currency = "INR",
                Amount = p.Amount
            };
            var context = await LoadContextAsync(probe, ct);
            if (context == null || !await VerifyAsync(context, ct))
                return new("ReviewRequired", "Original payment and ledger verification failed.");
            var remote = await _gateway.FetchPaymentDisputesAsync(hospitalId, o.Mode,
                p.GatewayPaymentId!, o.CashfreeCredentialId.Value, ct);
            if (remote.ValueKind != JsonValueKind.Array)
                return new("ReviewRequired", "Unsupported dispute list schema.");
            var ids = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var results = new System.Collections.Generic.List<(string Id, string Status, decimal Amount)>();
            if (remote.GetArrayLength() > 100) return new("ReviewRequired", "Dispute list exceeds safe discovery limit.");
            // Validate every entry before writing any dispute.
            foreach (var row in remote.EnumerateArray())
            {
                var id = Text(row, "dispute_id");
                if (!ValidId(id) || !ids.Add(id!))
                    return new("ReviewRequired", "Invalid or duplicate remote dispute identity.");
                var detail = await _gateway.FetchDisputeAsync(hospitalId, o.Mode, id!, o.CashfreeCredentialId.Value, ct);
                var status = Text(detail, "dispute_status");
                if (Text(detail, "dispute_id") != id || Text(detail, "cf_payment_id") != p.GatewayPaymentId ||
                    Text(detail, "order_id") != o.GatewayOrderId || Text(detail, "dispute_currency") != "INR" ||
                    !detail.TryGetProperty("dispute_amount", out var a) || a.ValueKind != JsonValueKind.Number ||
                    !a.TryGetDecimal(out var amount) || amount <= 0 || amount > p.Amount || decimal.Round(amount, 2) != amount ||
                    string.IsNullOrWhiteSpace(status) || status.Length > 100)
                    return new("ReviewRequired", "Remote dispute identity or schema mismatch.");
                results.Add((id!, status!, amount));
            }
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (await LoadContextAsync(probe, ct) == null)
                return new("ReviewRequired", "Original payment changed during discovery.");
            var saved = new System.Collections.Generic.List<HospitalPaymentDispute>();
            foreach (var item in results)
            {
                var matches = await _db.HospitalPaymentDisputes.Where(x => x.HospitalId == hospitalId &&
                    x.GatewayDisputeId == item.Id).Take(2).ToListAsync(ct);
                if (matches.Count > 1) return new("ReviewRequired", "Ambiguous dispute identity.");
                var d = matches.SingleOrDefault();
                if (d != null)
                {
                    if (d.Provider != "Cashfree" || d.Mode != o.Mode || d.CashfreeCredentialId != o.CashfreeCredentialId ||
                        d.HospitalPaymentTransactionId != p.Id || d.GatewayPaymentId != p.GatewayPaymentId ||
                        d.Amount != item.Amount || await LoadContextAsync(d, ct) == null)
                        return new("ReviewRequired", "Existing dispute identity mismatch.");
                    // Existing status is refreshed only through explicit reconciliation.
                }
                else
                {
                    d = new HospitalPaymentDispute
                    {
                        HospitalId = hospitalId,
                        BranchId = o.BranchId,
                        BillingId = p.BillingId,
                        HospitalPaymentTransactionId = p.Id,
                        HospitalPaymentOrderId = o.Id,
                        Provider = "Cashfree",
                        Mode = o.Mode,
                        CashfreeCredentialId = o.CashfreeCredentialId,
                        GatewayDisputeId = item.Id,
                        GatewayPaymentId = p.GatewayPaymentId!,
                        GatewayOrderId = o.GatewayOrderId,
                        Amount = item.Amount,
                        Currency = "INR",
                        Status = "ReviewRequired",
                        GatewayStatus = item.Status,
                        RequiresManualReview = true,
                        LastGatewayCheckAtUtc = DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };
                    _db.HospitalPaymentDisputes.Add(d);
                }
                saved.Add(d);
            }
            await _db.SaveChangesAsync(ct);
            foreach (var d in saved) await LinkInboxAsync(d, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new("RemoteEvidenceRetrieved", "Dispute records saved for review; no financial changes.",
                Data: new { transactionId, disputes = saved.Select(View).ToArray(), financialImpactChanged = false });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning("Dispute discovery failed. Hospital={HospitalId}, Transaction={TransactionId}, ErrorType={ErrorType}",
                hospitalId, transactionId, ex.GetType().Name);
            return new("GatewayUnavailable", "Dispute discovery unavailable.");
        }
        finally { _db.ChangeTracker.Clear(); }
    }

    // Link authenticated inbox entries to their verified local dispute. Receipt is
    // not completion; leave processing state and financial flags unchanged.
    private async Task LinkInboxAsync(HospitalPaymentDispute d, CancellationToken ct)
    {
        var events = await _db.Set<HospitalPaymentWebhookEvent>().Where(x =>
            x.HospitalId == d.HospitalId && x.Provider == "Cashfree" && x.Mode == d.Mode &&
            x.CashfreeCredentialId == d.CashfreeCredentialId && x.SignatureVerified &&
            x.EventCategory == HospitalPaymentWebhookEvent.CategoryDispute &&
            x.GatewayDisputeId == d.GatewayDisputeId && x.GatewayPaymentId == d.GatewayPaymentId &&
            x.GatewayOrderId == d.GatewayOrderId && x.HospitalPaymentTransactionId == d.HospitalPaymentTransactionId &&
            (x.HospitalPaymentDisputeId == null || x.HospitalPaymentDisputeId == d.Id)).ToListAsync(ct);
        foreach (var e in events)
        {
            e.HospitalPaymentDisputeId = d.Id;
            e.UpdatedAtUtc = DateTime.UtcNow;
        }
    }

    // Recover a durable authenticated trigger. No raw signature or patient data
    // is needed: the stored identity is checked against the original ledger,
    // then the current dispute is fetched independently using the pinned merchant.
    // Caller must authorize hospital Admin access. Never call for arbitrary JSON.
    public async Task<DisputeResult> RecoverInboxEventAsync(int hospitalId, long eventId,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (eventId <= 0) return new("Invalid", "Valid inbox event ID required.");
        try
        {
            var inbox = _db.Set<HospitalPaymentWebhookEvent>();
            var e = await inbox.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == eventId && x.HospitalId == hospitalId, ct);
            if (e == null) return new("NotFound", "Inbox event not found.");
            if (e.Provider != "Cashfree" || e.EventCategory != HospitalPaymentWebhookEvent.CategoryDispute ||
                !e.SignatureVerified || !e.PayloadSanitized || e.Mode is not ("Test" or "Live") ||
                e.CashfreeCredentialId is null or <= 0 || e.HospitalPaymentTransactionId is null or <= 0 ||
                e.HospitalPaymentOrderId is null or <= 0 || !ValidId(e.GatewayDisputeId) ||
                !ValidId(e.GatewayPaymentId) || !ValidId(e.GatewayOrderId) || e.FinancialImpactApplied)
                return new("ReviewRequired", "Inbox event is not eligible for evidence recovery.");

            var p = await _db.HospitalPaymentTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == e.HospitalPaymentTransactionId && x.HospitalId == hospitalId, ct);
            if (p == null) return new("ReviewRequired", "Original payment not found.");
            var probe = new HospitalPaymentDispute
            {
                HospitalId = hospitalId,
                BranchId = e.BranchId,
                BillingId = e.BillingId,
                HospitalPaymentTransactionId = p.Id,
                HospitalPaymentOrderId = e.HospitalPaymentOrderId,
                Provider = "Cashfree",
                Mode = e.Mode,
                CashfreeCredentialId = e.CashfreeCredentialId,
                GatewayDisputeId = e.GatewayDisputeId!,
                GatewayPaymentId = e.GatewayPaymentId!,
                GatewayOrderId = e.GatewayOrderId,
                Amount = p.Amount,
                Currency = "INR"
            };
            var context = await LoadContextAsync(probe, ct);
            if (context == null || !await VerifyAsync(context, ct))
                return new("ReviewRequired", "Original payment or merchant could not be verified.");

            var remote = await _gateway.FetchDisputeAsync(hospitalId, e.Mode,
                e.GatewayDisputeId!, e.CashfreeCredentialId.Value, ct);
            var status = Text(remote, "dispute_status");
            if (remote.ValueKind != JsonValueKind.Object ||
                Text(remote, "dispute_id") != e.GatewayDisputeId ||
                Text(remote, "cf_payment_id") != e.GatewayPaymentId ||
                Text(remote, "order_id") != e.GatewayOrderId || Text(remote, "dispute_currency") != "INR" ||
                !remote.TryGetProperty("dispute_amount", out var amountElement) ||
                amountElement.ValueKind != JsonValueKind.Number || !amountElement.TryGetDecimal(out var amount) ||
                amount <= 0m || amount > p.Amount || decimal.Round(amount, 2) != amount ||
                string.IsNullOrWhiteSpace(status) || status.Length > 100)
                return new("ReviewRequired", "Remote dispute identity or response schema mismatch.");

            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var current = await inbox.SingleOrDefaultAsync(x => x.Id == eventId && x.HospitalId == hospitalId, ct);
            if (current == null || current.Provider != e.Provider || current.EventCategory != e.EventCategory ||
                current.Mode != e.Mode || current.CashfreeCredentialId != e.CashfreeCredentialId ||
                current.GatewayDisputeId != e.GatewayDisputeId || current.GatewayPaymentId != e.GatewayPaymentId ||
                current.GatewayOrderId != e.GatewayOrderId || current.HospitalPaymentTransactionId != e.HospitalPaymentTransactionId ||
                current.HospitalPaymentOrderId != e.HospitalPaymentOrderId || current.BranchId != e.BranchId ||
                current.BillingId != e.BillingId || current.PayloadHash != e.PayloadHash ||
                !current.SignatureVerified || !current.PayloadSanitized || current.FinancialImpactApplied ||
                current.UpdatedAtUtc != e.UpdatedAtUtc || await LoadContextAsync(probe, ct) == null)
                return new("ReviewRequired", "Inbox or payment mapping changed during recovery.");
            var rows = await _db.HospitalPaymentDisputes.Where(x => x.HospitalId == hospitalId &&
                x.GatewayDisputeId == e.GatewayDisputeId).Take(2).ToListAsync(ct);
            if (rows.Count > 1) return new("ReviewRequired", "Ambiguous dispute identity.");
            var d = rows.SingleOrDefault();
            if (d != null && (d.Provider != "Cashfree" || d.Mode != e.Mode ||
                d.CashfreeCredentialId != e.CashfreeCredentialId || d.HospitalPaymentTransactionId != p.Id ||
                d.GatewayPaymentId != e.GatewayPaymentId || d.Amount != amount ||
                await LoadContextAsync(d, ct) == null))
                return new("ReviewRequired", "Existing dispute identity mismatch.");
            if (current.HospitalPaymentDisputeId.HasValue &&
                (d == null || current.HospitalPaymentDisputeId != d.Id))
                return new("ReviewRequired", "Inbox already linked to a different dispute.");
            var now = DateTime.UtcNow;
            if (d == null)
            {
                d = probe;
                d.BranchId = context.Order.BranchId;
                d.BillingId = p.BillingId;
                d.Amount = amount;
                d.Status = "ReviewRequired";
                d.RequiresManualReview = true;
                d.GatewayStatus = status;
                d.LastGatewayCheckAtUtc = now;
                d.CreatedAt = now;
                d.UpdatedAt = now;
                _db.HospitalPaymentDisputes.Add(d);
                await _db.SaveChangesAsync(ct);
            }
            // Existing dispute status is refreshed only by ReconcileAsync, which
            // has its own optimistic snapshot check; never overwrite it here.
            current.HospitalPaymentDisputeId = d.Id;
            current.GatewayVerified = true;
            current.GatewayVerifiedAtUtc = now;
            current.LastReconciliationAttemptAtUtc = now;
            current.ReconciliationNotes = "Original payment and dispute identity verified; financial outcome pending manual review.";
            current.UpdatedAtUtc = now;
            // Keep processing/financial state and retry policy unchanged.
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new("RemoteEvidenceRetrieved", "Inbox linked to verified dispute. No financial adjustment made.",
                d.Id, new { eventId, gatewayStatus = status, financialImpactChanged = false });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("Dispute inbox recovery failed. Hospital={HospitalId}, Event={EventId}, ErrorType={ErrorType}",
                hospitalId, eventId, ex.GetType().Name);
            return new("GatewayUnavailable", "Inbox recovery could not be confirmed; check the stored event before retrying.");
        }
        finally { _db.ChangeTracker.Clear(); }
    }

    // Signed webhook trigger for a known dispute only. The controller supplies
    // the identifiers extracted from a confirmed provider payload schema.
    // No acknowledgement of durable processing is implied by a successful lookup.
    public async Task<DisputeResult> ProcessWebhookAsync(int hospitalId, string mode,
        string gatewayDisputeId, byte[] rawBody, string timestamp, string signature,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0 || mode is not ("Test" or "Live") || !ValidId(gatewayDisputeId) ||
            rawBody == null || rawBody.Length == 0 || rawBody.Length > 1024 * 1024)
            return new("Invalid", "Invalid dispute event context.");
        var rows = await _db.HospitalPaymentDisputes.AsNoTracking().Where(x =>
            x.HospitalId == hospitalId && x.Provider == "Cashfree" && x.Mode == mode &&
            x.GatewayDisputeId == gatewayDisputeId).Take(2).ToListAsync(ct);
        if (rows.Count != 1 || rows[0].CashfreeCredentialId is null or <= 0)
            return new("ReviewRequired", "Unique original dispute mapping required.");
        var d = rows[0];
        if (!await _gateway.VerifyWebhookSignatureAsync(hospitalId, mode, rawBody, timestamp,
            signature, d.CashfreeCredentialId!.Value, ct))
            return new("Unauthorized", "Invalid webhook signature.");
        // Refresh verified evidence only; no financial mutation is performed.
        return await ReconcileAsync(hospitalId, d.Id, ct);
    }
}
