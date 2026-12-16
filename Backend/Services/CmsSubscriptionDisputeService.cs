using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// CMS owner domain only. Controllers must authorize SuperAdmin before calling.
// No dispute mutation, evidence submission or financial posting is performed.
public sealed class CmsSubscriptionDisputeService
{
    private readonly AppDbContext _db;
    private readonly CmsSubscriptionCashfreeService _gateway;
    private readonly ILogger<CmsSubscriptionDisputeService> _logger;

    public CmsSubscriptionDisputeService(AppDbContext db,
        CmsSubscriptionCashfreeService gateway,
        ILogger<CmsSubscriptionDisputeService> logger)
    {
        _db = db;
        _gateway = gateway;
        _logger = logger;
    }

    public sealed record Result(string Status, string Message, object? Data = null);

    private static bool ValidId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 150 &&
        System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[A-Za-z0-9_-]+\z");

    public async Task<Result> GetDisputesAsync(string mode = "All", string? status = null,
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (mode is not ("All" or "Test" or "Live") || status?.Length > 40 ||
            page is < 1 or > 100000 || pageSize is < 1 or > 100)
            return new("Invalid", "Invalid mode, status or pagination.");
        var query = _db.CmsSubscriptionDisputes.AsNoTracking();
        if (mode != "All") query = query.Where(x => x.Mode == mode);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new {
                x.Id,
                x.SubscriptionPurchaseId,
                x.Provider,
                x.Mode,
                x.GatewayDisputeId,
                x.GatewayPaymentId,
                x.Amount,
                x.Currency,
                x.Status,
                x.EvidenceDueBy,
                x.CreatedAt,
                x.UpdatedAt,
                x.ClosedAt,
                x.OriginalPaymentVerified,
                x.GatewayDisputeVerified,
                x.RequiresManualReview,
                x.FinancialImpactApplied
            }).ToListAsync(ct);
        return new("Success", "Stored CMS dispute records.", new
        {
            paymentDomain = "CMS_SUBSCRIPTIONS",
            page,
            pageSize,
            total,
            disputes = rows,
            gatewayActionsEnabled = false,
            financialPostingEnabled = false
        });
    }

    public async Task<Result> VerifyOriginalPaymentAsync(long disputeId, CancellationToken ct = default)
    {
        if (disputeId <= 0) return new("Invalid", "Valid local dispute ID required.");
        try
        {
            var d = await _db.CmsSubscriptionDisputes.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == disputeId, ct);
            if (d == null) return new("NotFound", "CMS subscription dispute not found.");
            if (d.Provider != "Cashfree" || d.CashfreeCredentialId is null or <= 0 ||
                d.SubscriptionPurchaseId <= 0 || d.Mode is not ("Test" or "Live") ||
                d.Currency != "INR" || d.Amount <= 0m || decimal.Round(d.Amount, 2) != d.Amount ||
                !ValidId(d.GatewayOrderId) || !ValidId(d.GatewayPaymentId) || !ValidId(d.GatewayDisputeId))
                return new("ReviewRequired", "Missing or invalid original Cashfree identity.");
            if (await _db.CmsSubscriptionDisputes.AsNoTracking().CountAsync(x =>
                x.Provider == "Cashfree" && x.Mode == d.Mode && x.GatewayDisputeId == d.GatewayDisputeId, ct) != 1)
                return new("ReviewRequired", "Ambiguous dispute identity.");
            var verified = await _gateway.VerifyDisputeOriginalPaymentAsync(d.SubscriptionPurchaseId,
                d.Mode, d.GatewayOrderId!, d.GatewayPaymentId, d.Amount, d.CashfreeCredentialId.Value, ct);
            if (!verified) return new("ReviewRequired", "Original subscription payment did not match.");
            var current = await _db.CmsSubscriptionDisputes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == disputeId, ct);
            if (current == null || !current.RowVersion.SequenceEqual(d.RowVersion))
                return new("ReviewRequired", "Dispute changed during payment verification.");
            // Report this lookup only; do not persist a broader verification flag.
            return new("PaymentVerified", "Original payment verified; dispute evidence is not verified.", new
            {
                disputeId,
                d.SubscriptionPurchaseId,
                d.Mode,
                originalPaymentVerified = true,
                disputeEvidenceVerified = false,
                gatewayActionsEnabled = false,
                financialPostingEnabled = false
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("CMS dispute payment verification failed for {DisputeId}; error type {ErrorType}", disputeId, ex.GetType().Name);
            return new("GatewayUnavailable", "Payment verification could not be completed.");
        }
    }

    public async Task<Result> ReconcileAsync(long disputeId, CancellationToken ct = default)
    {
        var result = await VerifyOriginalPaymentAsync(disputeId, ct);
        if (result.Status != "PaymentVerified") return result;
        return new("IntegrationPending", "Original payment verified. Remote dispute retrieval and financial reconciliation are disabled.", result.Data);
    }

    public async Task<Result> ValidateActionAsync(long disputeId, string action, CancellationToken ct = default)
    {
        if (disputeId <= 0 || action is not ("Accept" or "Contest" or "SubmitEvidence"))
            return new("Invalid", "Valid dispute ID and action required.");
        var result = await VerifyOriginalPaymentAsync(disputeId, ct);
        if (result.Status != "PaymentVerified") return result;
        // No eligibility claim: the gateway contract and durable action reservation
        // must be implemented before a remote action can be authorized.
        return new("IntegrationPending", "Dispute action is disabled; no request was submitted.", new
        {
            disputeId,
            action,
            originalPaymentVerified = true,
            gatewayActionPerformed = false,
            gatewayActionEligibilityVerified = false,
            financialImpactChanged = false
        });
    }
}
