using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

using AuthDemo.Data;
using AuthDemo.Models;
using AuthDemo.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace AuthDemo.Controllers;

[ApiController]
[Route("api/cms/payments/reports")]
[Authorize(Roles = "SuperAdmin")]
public sealed class CmsPaymentRevenueReportsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICashfreeSettlementSummaryProvider _gateway;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment? _environment;

    public CmsPaymentRevenueReportsController(
        AppDbContext db,
        ICashfreeSettlementSummaryProvider gateway,
        IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _configuration = configuration;
        _environment = environment;
    }

    // CMS settlement request DTOs
    // These are specific to this controller.
    // Payment DTOs such as ContestPaymentDisputeDto remain in PaymentDto.cs.

    public sealed class CmsSettlementImportDto
    {
        public List<CmsSettlementRowDto> Rows { get; set; } = new();
    }

    public sealed class CmsSettlementRowDto
    {
        public long PurchaseId { get; set; }
        public string GatewayPaymentId { get; set; } = "";
        public string Mode { get; set; } = "Test";
        public string SettlementId { get; set; } = "";
        public DateTime SettledAt { get; set; }
        public decimal GrossAmount { get; set; }
        public decimal FeeAmount { get; set; }
        public decimal TaxAmount { get; set; }
    }

    private void AddCmsPaymentAudit(string action, string detail)
    {
        if (!int.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var userId))
        {
            return;
        }

        _db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            UserName = User.FindFirstValue(ClaimTypes.Name)
                ?? User.Identity?.Name
                ?? "SuperAdmin",
            Role = "SuperAdmin",
            Action = action,
            SystemAction = detail,
            IsLoginActivity = false,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Browser = Request.Headers.UserAgent.ToString(),
            Timestamp = DateTime.UtcNow,
            LoginTime = DateTime.UtcNow
        });
    }

    [HttpGet("subscriptions")]
    public async Task<IActionResult> SubscriptionRevenue(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string? mode = null)
    {
        Response.Headers["Cache-Control"] = "no-store";
        mode ??= await GetCmsMerchantModeAsync(HttpContext.RequestAborted);
        if (mode is not ("Test" or "Live" or "All"))
        {
            return BadRequest(new
            {
                message = "Specify Test, Live or All when no CMS Cashfree merchant mode is configured."
            });
        }

        var start = (from ?? DateTime.UtcNow.Date.AddDays(-30)).Date;
        var lastDate = (to ?? DateTime.UtcNow.Date).Date;
        if (lastDate == DateTime.MaxValue.Date) return BadRequest(new { message = "Invalid end date." });
        var end = lastDate.AddDays(1);

        if (end <= start || (end - start).TotalDays > 366)
        {
            return BadRequest(new
            {
                message = "Invalid date range; maximum is 366 days."
            });
        }

        // All is a comparison, never a combined financial total.
        // Keep the single-mode response contract intact for existing clients.
        if (mode == "All")
        {
            return Ok(new
            {
                paymentDomain = "CMS_SUBSCRIPTIONS",
                mode,
                from = start,
                to = end.AddDays(-1),
                includesMixedGatewayModes = false,
                combinedFinancialTotalsAvailable = false,
                byMode = new[]
                {
                    await BuildSubscriptionRevenueAsync(start, end, "Test"),
                    await BuildSubscriptionRevenueAsync(start, end, "Live")
                }
            });
        }
        return Ok(await BuildSubscriptionRevenueAsync(start, end, mode));
    }

    private async Task<object> BuildSubscriptionRevenueAsync(DateTime start, DateTime end, string mode)
    {
        var query = _db.SubscriptionPurchases
            .AsNoTracking()
            .Where(x =>
                x.IsGatewayPaymentVerified
                && x.PaymentStatus == "Paid"
                && x.Amount > 0m
                && x.GatewayPaymentId != null && x.GatewayPaymentId != ""
                && x.PaidAt >= start
                && x.PaidAt < end
                && x.GatewayMode == mode);

        var gross = await query.SumAsync(x => (decimal?)x.Amount) ?? 0m;
        var count = await query.CountAsync();

        var byType = await query
            .GroupBy(x => x.PurchaseType)
            .Select(g => new
            {
                purchaseType = g.Key,
                count = g.Count(),
                amount = g.Sum(x => x.Amount)
            })
            .ToListAsync();

        var refundQuery = _db.CmsSubscriptionRefunds
            .AsNoTracking()
            .Where(x =>
                x.CompletedAt >= start
                && x.CompletedAt < end
                && x.Status == "processed"
                && x.Amount > 0m
                && _db.SubscriptionPurchases.Any(p => p.Id == x.SubscriptionPurchaseId &&
                    p.GatewayMode == x.Mode && p.GatewayPaymentId == x.GatewayPaymentId &&
                    p.GatewayPaymentId != null && p.GatewayPaymentId != "" &&
                    p.IsGatewayPaymentVerified && p.PaymentStatus == "Paid" && p.Amount >= x.Amount));

        if (mode != "All")
            refundQuery = refundQuery.Where(x => x.Mode == mode);

        var refunds = await refundQuery
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;

        var settlementQuery = _db.CmsSubscriptionSettlementRecords
            .AsNoTracking()
            .Where(x => x.SettledAt >= start && x.SettledAt < end &&
                _db.SubscriptionPurchases.Any(p => p.Id == x.SubscriptionPurchaseId &&
                    p.GatewayMode == x.Mode && p.GatewayPaymentId == x.GatewayPaymentId &&
                    p.IsGatewayPaymentVerified && p.PaymentStatus == "Paid"));

        if (mode != "All")
            settlementQuery = settlementQuery.Where(x => x.Mode == mode);

        var settlements =
            await settlementQuery.SumAsync(x => (decimal?)x.NetAmount) ?? 0m;

        var settlementGross =
            await settlementQuery.SumAsync(x => (decimal?)x.GrossAmount) ?? 0m;

        var settlementFees =
            await settlementQuery.SumAsync(x => (decimal?)x.FeeAmount) ?? 0m;

        var settlementTax =
            await settlementQuery.SumAsync(x => (decimal?)x.TaxAmount) ?? 0m;

        var pendingRefundQuery = _db.CmsSubscriptionRefunds
            .AsNoTracking()
            .Where(x =>
                x.CreatedAt >= start
                && x.CreatedAt < end
                && (x.Status == "requested" || x.Status == "pending" || x.Status == "processing" || x.Status == "ReviewRequired"));

        if (mode != "All")
            pendingRefundQuery = pendingRefundQuery.Where(x => x.Mode == mode);

        var pendingRefunds = await pendingRefundQuery.CountAsync();

        var disputeQuery = _db.CmsSubscriptionDisputes
            .AsNoTracking()
            .Where(x => x.CreatedAt >= start && x.CreatedAt < end);

        if (mode != "All")
            disputeQuery = disputeQuery.Where(x => x.Mode == mode);

        var openDisputes = await disputeQuery.CountAsync(
            x => x.Status != "Won"
                && x.Status != "Lost"
                && x.Status != "Closed");

        var lostDisputeQuery = _db.CmsSubscriptionDisputes
            .AsNoTracking()
            .Where(x =>
                x.Status == "Lost"
                && x.ClosedAt >= start
                && x.ClosedAt < end
                && x.Mode == mode);

        var lostDisputeAmount =
            await lostDisputeQuery.SumAsync(x => (decimal?)x.Amount) ?? 0m;

        var payoutQuery = _db.CmsGatewaySettlements
            .AsNoTracking()
            .Where(x =>
                x.SettledAt >= start
                && x.SettledAt < end
                && x.Status == "processed");

        if (mode != "All")
            payoutQuery = payoutQuery.Where(x => x.Mode == mode);

        var providerSettlementPayouts =
            await payoutQuery.SumAsync(x => (decimal?)x.Amount) ?? 0m;

        var providerSettlementFees =
            await payoutQuery.SumAsync(x => (decimal?)x.FeeAmount) ?? 0m;

        var providerSettlementTax =
            await payoutQuery.SumAsync(x => (decimal?)x.TaxAmount) ?? 0m;

        return new
        {
            paymentDomain = "CMS_SUBSCRIPTIONS",
            mode,
            isSandbox = mode == "Test",
            includesMixedGatewayModes = false,
            realMoneyReport = mode == "Live",
            from = start,
            to = end.AddDays(-1),
            verifiedGrossCollections = gross,
            refunds,
            netCollections = gross - refunds - lostDisputeAmount,
            collectionsBeforeDisputeEstimate = gross - refunds,
            netCollectionsIsEstimate = true,
            lostDisputeAmountIndependentlyVerified = false,
            chargebackFinancialTotalsAvailable = false,
            financialPostingEnabled = false,
            hospitalChargebacksIncluded = false,
            settledGrossAmount = settlementGross,
            providerFees = settlementFees,
            providerFeeTax = settlementTax,
            settledNetAmount = settlements,
            unsettledGatewayAmount = gross - settlementGross,
            providerSettlementPayouts,
            providerSettlementFees,
            providerSettlementTax,
            verifiedPurchaseCount = count,
            byPurchaseType = byType,
            pendingRefunds,
            openDisputes,
            lostDisputeAmount,
            note = (mode == "Test" ? "Sandbox data only; no real money transferred. " : "Live-mode records only; bank credit is not independently verified. ") +
                "Hospital patient collections are excluded. Historical providers are included. Net collections and unsettled amounts are period estimates, not verified profit or bank balances. Refund and dispute overlap requires review."
        };
    }

    // Separate SuperAdmin oversight report. Never mix hospital adjustments
    // with CMS subscription collections or treat candidate amounts as losses.
    [HttpGet("hospital-chargebacks")]
    public async Task<IActionResult> HospitalChargebackOverview(
        [FromQuery] int hospitalId,
        [FromQuery] string? mode = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken ct = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (hospitalId > 0 && mode == null)
            mode = await _db.HospitalMerchantSettings.AsNoTracking()
                .Where(x => x.HospitalId == hospitalId && x.Provider == "Cashfree")
                .Select(x => x.Mode).SingleOrDefaultAsync(ct);
        if (hospitalId <= 0 || mode is not ("Test" or "Live"))
            return BadRequest(new { message = "Valid hospital ID and Test or Live mode required." });
        var start = (from ?? DateTime.UtcNow.Date.AddDays(-30)).Date;
        var lastDate = (to ?? DateTime.UtcNow.Date).Date;
        if (lastDate == DateTime.MaxValue.Date)
            return BadRequest(new { message = "Invalid end date." });
        var end = lastDate.AddDays(1);
        if (end <= start || (end - start).TotalDays > 366)
            return BadRequest(new { message = "Invalid date range; maximum is 366 days." });
        if (!await _db.Hospitals.AsNoTracking().AnyAsync(x => x.Id == hospitalId, ct))
            return NotFound(new { message = "Hospital not found." });

        // This is an evidence-import cohort, not a settlement or accounting period.
        var rows = await _db.HospitalChargebackAdjustments.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.Provider == "Cashfree" &&
                x.Mode == mode && x.EvidenceFetchedAtUtc >= start && x.EvidenceFetchedAtUtc < end)
            .GroupBy(x => new { x.BranchId, x.Status })
            .Select(g => new {
                branchId = g.Key.BranchId,
                status = g.Key.Status,
                count = g.Count(),
                manualReviewCount = g.Count(x => x.RequiresManualReview)
            })
            .ToListAsync(ct);

        return Ok(new
        {
            paymentDomain = "HOSPITAL_CHARGEBACKS",
            hospitalId,
            mode,
            from = start,
            to = lastDate,
            dateBasis = "EvidenceFetchedAtUtc",
            adjustmentCount = rows.Sum(x => x.count),
            candidateCount = rows.Where(x => x.status == "Candidate").Sum(x => x.count),
            manualReviewCount = rows.Sum(x => x.manualReviewCount),
            storedPostedStatusCount = rows.Where(x => x.status == "Posted").Sum(x => x.count),
            byBranch = rows.OrderBy(x => x.branchId).ThenBy(x => x.status).ToList(),
            financialPostingEnabled = false,
            financialTotalsAvailable = false,
            note = "Counts reflect stored evidence states only. Null branch means unattributed evidence. No debit, reversal, profit or loss is independently verified by this report. Hospital amounts are excluded from CMS subscription revenue."
        });
    }

    // CMS owner settlement metadata only. No hospital collections or bank secrets.
    [HttpGet("settlements")]
    public async Task<IActionResult> GetCmsSettlements(
        [FromQuery] string? mode = null, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        mode ??= await GetCmsMerchantModeAsync(ct);
        if (mode is not ("Test" or "Live") || page is < 1 or > 100000 ||
            pageSize is < 1 or > 100)
            return BadRequest(new { message = "Invalid mode or pagination." });

        var query = _db.CmsGatewaySettlements.AsNoTracking()
            .Where(x => x.Provider == "Cashfree" && x.Mode == mode);
        var total = await query.CountAsync(ct);
        var settlements = await query.OrderByDescending(x => x.SettledAt)
            .ThenByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.Id,
                x.SettlementId,
                x.Mode,
                x.Currency,
                x.Status,
                reportedPayout = x.Amount,
                x.FeeAmount,
                x.TaxAmount,
                x.SettledAt,
                x.SyncedAt,
                x.ReconciliationStatus,
                x.RequiresManualReview,
                x.RetryDisabled,
                storedGatewayVerified = x.GatewayVerified,
                storedTransactionMatchingVerified = x.TransactionMatchingVerified,
                storedBankCreditVerified = x.BankCreditVerified
            }).ToListAsync(ct);
        return Ok(new
        {
            paymentDomain = "CMS_SUBSCRIPTIONS",
            mode,
            page,
            pageSize,
            total,
            settlements,
            financialPostingEnabled = false,
            verificationPerformedByReport = false
        });
    }

    // Preview independently retrieved evidence; never accept client amounts.
    [HttpPost("settlements/{settlementRecordId:long}/reconcile")]
    public async Task<IActionResult> PreviewCmsSettlement(
        [FromRoute] long settlementRecordId,
        [FromServices] CmsSettlementReconciliationService service,
        CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (settlementRecordId <= 0)
            return BadRequest(new { message = "Valid settlement record ID required." });
        var result = await service.ReconcileAsync(settlementRecordId, ct);
        return result.Status switch
        {
            "InvalidRequest" => BadRequest(result),
            "NotFound" => NotFound(result),
            "IntegrationPending" => StatusCode(503, result),
            "GatewayUnavailable" => StatusCode(502, result),
            // A completed preview still requires review; it is not a posting.
            "ReviewRequired" when result.Data != null => Ok(result),
            _ => Conflict(result)
        };
    }

    [HttpPost("settlements/reconcile")]
    public IActionResult ReconcileCmsSettlements(
        [FromBody] CmsSettlementImportDto dto)
    {
        // Client-provided amounts are not independent gateway evidence.
        return StatusCode(503, new
        {
            status = "IntegrationPending",
            message = "CMS transaction-level Cashfree reconciliation is not enabled. No settlement rows were written."
        });
    }

    [HttpPost("settlements/sync")]
    public async Task<IActionResult> SyncCmsSettlements(
        [FromQuery] string? mode = null,
        [FromQuery] DateTime from = default,
        [FromQuery] DateTime to = default,
        CancellationToken ct = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        mode ??= await GetCmsMerchantModeAsync(ct);
        if (!PaymentModePolicy.IsValidMode(mode)) return BadRequest(new { message = "Specify Test or Live mode." });
        if (mode != "Live" || !IsLiveSettlementEnvironment()) return Conflict(new { message = "Settlement import requires Live mode and a non-Sandbox deployment." });
        if (!SyncEnabled()) return StatusCode(503, new { status = "IntegrationPending", message = "Cashfree settlement import is disabled." });
        if (from == default || to == default || to <= from || (to - from).TotalDays > 93)
            return BadRequest(new { message = "Provide a UTC date range of at most 93 days." });
        if (from.Kind == DateTimeKind.Local || to.Kind == DateTimeKind.Local)
            return BadRequest(new { message = "Use UTC timestamps." });
        from = DateTime.SpecifyKind(from, DateTimeKind.Utc);
        to = DateTime.SpecifyKind(to, DateTimeKind.Utc);
        if (to > DateTime.UtcNow) return BadRequest(new { message = "End date cannot be in the future." });
        try
        {
            var merchant = await _db.CmsOwnerMerchantSettings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, ct);
            if (merchant == null || merchant.Provider != "Cashfree" || merchant.Mode != mode ||
                !merchant.IsEnabled || !merchant.IsCredentialVerified || merchant.KycStatus != "Approved" ||
                string.IsNullOrWhiteSpace(merchant.ProviderMerchantAccountId))
                return Conflict(new { message = "An approved verified CMS Cashfree merchant is required." });
            var account = merchant.ProviderMerchantAccountId;
            var credentials = await _db.CashfreeMerchantCredentials.AsNoTracking().Where(x =>
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == mode).Take(2).ToListAsync(ct);
            if (credentials.Count != 1 || !credentials[0].CanUseForNewPayments("CMS", null, mode))
                return Conflict(new { message = "CMS merchant credential history requires review." });
            var credential = credentials[0];
            if (await _db.HospitalMerchantSettings.AnyAsync(x => x.Provider == "Cashfree" &&
                x.Mode == mode && x.ProviderMerchantAccountId == account, ct))
                return Conflict(new { message = "CMS merchant overlaps a hospital merchant." });
            if (!SyncEnabled()) return StatusCode(503, new { message = "Settlement import disabled before gateway fetch." });
            var summaries = await _gateway.FetchAsync("CMS", null, mode, credential.Id, from, to, ct);
            if (summaries == null || summaries.Count > 10000)
                return StatusCode(502, new { message = "Invalid settlement batch." });
            var unique = new Dictionary<string, CashfreeSettlementSummary>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in summaries)
            {
                if (item == null || !ValidId(item.Id) || !ValidId(item.Utr) || item.Status != "processed" ||
                    item.CreatedAt.Kind != DateTimeKind.Utc || item.CreatedAt < from || item.CreatedAt > to ||
                    item.Amount <= 0m || item.Fees < 0m || item.Tax < 0m ||
                    new[] { item.Amount, item.Fees, item.Tax }.Any(x => decimal.Round(x, 2) != x))
                    return StatusCode(502, new { message = "Invalid settlement evidence; no rows imported." });
                if (unique.TryGetValue(item.Id, out var previous) && previous != item)
                    return Conflict(new { message = "Conflicting settlement IDs." });
                unique[item.Id] = item;
            }
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await _db.CmsOwnerMerchantSettings.AsNoTracking().AnyAsync(x => x.Id == 1 &&
                    x.Provider == "Cashfree" && x.Mode == mode && x.IsEnabled && x.IsCredentialVerified &&
                    x.KycStatus == "Approved" && x.ProviderMerchantAccountId == account, ct) ||
                !await _db.CashfreeMerchantCredentials.AsNoTracking().AnyAsync(x => x.Id == credential.Id &&
                    x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == mode && x.IsActive &&
                    x.IsVerified && x.RetiredAt == null && x.EncryptedAppId == credential.EncryptedAppId &&
                    x.EncryptedSecretKey == credential.EncryptedSecretKey, ct) ||
                await _db.CashfreeMerchantCredentials.CountAsync(x => x.MerchantType == "CMS" &&
                    x.HospitalId == null && x.Mode == mode, ct) != 1 ||
                await _db.HospitalMerchantSettings.AnyAsync(x => x.Provider == "Cashfree" && x.Mode == mode &&
                    x.ProviderMerchantAccountId == account, ct))
                return Conflict(new { message = "Merchant mapping changed during import." });
            int inserted = 0, existing = 0, conflicts = 0;
            var now = DateTime.UtcNow;
            foreach (var item in unique.Values)
            {
                var row = await _db.CmsGatewaySettlements.SingleOrDefaultAsync(x => x.Mode == mode && x.SettlementId == item.Id, ct);
                if (row != null)
                {
                    if (row.Provider != "Cashfree" || row.CashfreeCredentialId != credential.Id ||
                        row.ProviderMerchantAccountId != account || row.CfSettlementId != item.Id || row.Currency != "INR" ||
                        row.Status != item.Status || row.Amount != item.Amount || row.FeeAmount != item.Fees ||
                        row.TaxAmount != item.Tax || row.Utr != item.Utr || row.SettledAt != item.CreatedAt) conflicts++;
                    else existing++;
                    continue;
                }
                _db.CmsGatewaySettlements.Add(new CmsGatewaySettlement
                {
                    Mode = mode,
                    SettlementId = item.Id,
                    Provider = "Cashfree",
                    CashfreeCredentialId = credential.Id,
                    CfSettlementId = item.Id,
                    ProviderMerchantAccountId = account,
                    Currency = "INR",
                    Status = item.Status,
                    Amount = item.Amount,
                    NetAmount = item.Amount,
                    FeeAmount = item.Fees,
                    TaxAmount = item.Tax,
                    Utr = item.Utr,
                    SettledAt = item.CreatedAt,
                    SyncedAt = now,
                    GatewayProcessedAtUtc = item.CreatedAt,
                    LastGatewayCheckAtUtc = now,
                    LastSuccessfulSyncAtUtc = now,
                    LastSyncAttemptAtUtc = now,
                    SyncAttemptCount = 1,
                    UpdatedAtUtc = now,
                    ReconciliationStatus = "Pending"
                });
                inserted++;
            }
            if (!SyncEnabled()) return StatusCode(503, new { message = "Settlement import disabled during execution." });
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(new
            {
                paymentDomain = "CMS_SUBSCRIPTIONS",
                mode,
                fetched = summaries.Count,
                inserted,
                updated = 0,
                existing,
                conflicts,
                status = conflicts == 0 ? "Imported" : "ReviewRequired",
                transactionReconciliationCompleted = false,
                bankPayoutIndependentlyVerified = false
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            _db.ChangeTracker.Clear();
            return StatusCode(502, new { status = "ReviewRequired", message = "Settlement import could not be confirmed. Check existing records before retrying." });
        }
    }

    private Task<string?> GetCmsMerchantModeAsync(CancellationToken ct) =>
        _db.CmsOwnerMerchantSettings.AsNoTracking()
            .Where(x => x.Id == 1 && x.Provider == "Cashfree")
            .Select(x => (string?)x.Mode).SingleOrDefaultAsync(ct);

    // Live settlement sync requires non-sandbox Production OR explicit opt-in
    // Payments:AllowLiveInDevelopment with matching isolation target.
    private bool IsLiveSettlementEnvironment() =>
        PaymentModePolicy.IsLiveSettlementEnvironmentAllowed(_configuration, _db, _environment);

    private bool SyncEnabled() => IsLiveSettlementEnvironment() && _configuration.GetValue<bool>("Payments:SettlementSync:Enabled") &&
        _configuration.GetValue<bool>("Payments:SettlementSync:CashfreeSummaryVerified");

    private static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 150 && value == value.Trim();

    // Swagger multipart/form-data upload configuration
    [HttpPost("disputes/{disputeId:long}/documents")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> UploadCmsDisputeEvidence(
        [FromRoute] long disputeId,
        IFormFile file)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (disputeId <= 0) return BadRequest(new { message = "Invalid dispute ID." });
        if (!await _db.CmsSubscriptionDisputes.AsNoTracking().AnyAsync(x => x.Id == disputeId))
            return NotFound(new { message = "CMS subscription dispute not found." });
        return StatusCode(503, new
        {
            status = "IntegrationPending",
            message = "CMS Cashfree dispute actions are not enabled. No evidence was transmitted or financial state changed."
        });
    }

    [HttpPost("disputes/{disputeId:long}/contest")]
    public async Task<IActionResult> ContestCmsDispute(
        [FromRoute] long disputeId,
        [FromBody] ContestPaymentDisputeDto dto)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (disputeId <= 0) return BadRequest(new { message = "Invalid dispute ID." });
        if (!await _db.CmsSubscriptionDisputes.AsNoTracking().AnyAsync(x => x.Id == disputeId))
            return NotFound(new { message = "CMS subscription dispute not found." });
        return StatusCode(503, new
        {
            status = "IntegrationPending",
            message = "CMS Cashfree dispute actions are not enabled. No evidence was transmitted or financial state changed."
        });
    }

    [HttpPost("disputes/{disputeId:long}/accept")]
    public async Task<IActionResult> AcceptCmsDispute(
        [FromRoute] long disputeId)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (disputeId <= 0) return BadRequest(new { message = "Invalid dispute ID." });
        if (!await _db.CmsSubscriptionDisputes.AsNoTracking().AnyAsync(x => x.Id == disputeId))
            return NotFound(new { message = "CMS subscription dispute not found." });
        return StatusCode(503, new
        {
            status = "IntegrationPending",
            message = "CMS Cashfree dispute actions are not enabled. No evidence was transmitted or financial state changed."
        });
    }

    // New paged route leaves the legacy dispute list response unchanged.
    [HttpGet("disputes/paged")]
    public async Task<IActionResult> GetPagedCmsDisputes(
        [FromServices] CmsSubscriptionDisputeService service,
        [FromQuery] string mode = "All", [FromQuery] string? status = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        return CmsDisputeResponse(await service.GetDisputesAsync(mode, status, page, pageSize, ct));
    }

    [HttpPost("disputes/{disputeId:long}/verify-payment")]
    public async Task<IActionResult> VerifyCmsDisputePayment(
        [FromRoute] long disputeId,
        [FromServices] CmsSubscriptionDisputeService service, CancellationToken ct)
    {
        return CmsDisputeResponse(await service.VerifyOriginalPaymentAsync(disputeId, ct));
    }

    [HttpPost("disputes/{disputeId:long}/reconcile")]
    public async Task<IActionResult> ReconcileCmsDispute(
        [FromRoute] long disputeId,
        [FromServices] CmsSubscriptionDisputeService service, CancellationToken ct)
    {
        return CmsDisputeResponse(await service.ReconcileAsync(disputeId, ct));
    }

    [HttpPost("disputes/{disputeId:long}/validate-action")]
    public async Task<IActionResult> ValidateCmsDisputeAction(
        [FromRoute] long disputeId, [FromQuery] string action,
        [FromServices] CmsSubscriptionDisputeService service, CancellationToken ct)
    {
        return CmsDisputeResponse(await service.ValidateActionAsync(disputeId, action, ct));
    }

    private IActionResult CmsDisputeResponse(CmsSubscriptionDisputeService.Result result)
    {
        Response.Headers["Cache-Control"] = "no-store";
        return result.Status switch
        {
            "Success" or "PaymentVerified" => Ok(result),
            "Invalid" => BadRequest(result),
            "NotFound" => NotFound(result),
            "GatewayUnavailable" => StatusCode(502, result),
            "IntegrationPending" => StatusCode(503, result),
            _ => Conflict(result)
        };
    }

    // Inbox metadata only. Receipt does not prove dispute attribution or financial impact.
    [HttpGet("disputes/inbox")]
    public async Task<IActionResult> GetCmsDisputeInbox(
        [FromQuery] string mode = "All", [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (mode is not ("All" or "Test" or "Live") ||
            page is < 1 or > 100000 || pageSize is < 1 or > 100)
            return BadRequest(new { message = "Invalid mode or pagination." });
        var query = _db.CmsPaymentWebhookEvents.AsNoTracking().Where(x =>
            x.EventId.StartsWith("cashfree:") &&
            (x.EventType.Contains("DISPUTE") || x.EventType.Contains("CHARGEBACK")));
        if (mode != "All") query = query.Where(x => x.Mode == mode);
        var total = await query.CountAsync(ct);
        var events = await query.OrderByDescending(x => x.ReceivedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new {
                x.Id,
                x.EventId,
                x.EventType,
                x.Mode,
                x.ProcessingStatus,
                x.ReceivedAt,
                x.AttemptCount,
                x.SubscriptionPurchaseId
            }).ToListAsync(ct);
        return Ok(new
        {
            paymentDomain = "CMS_SUBSCRIPTIONS",
            page,
            pageSize,
            total,
            events,
            financialPostingEnabled = false,
            disputeAttributionVerifiedByReport = false
        });
    }

    [HttpGet("disputes")]
    public async Task<IActionResult> CmsDisputes(
        [FromQuery] string mode = "All",
        [FromQuery] string? status = null)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (mode is not ("Test" or "Live" or "All"))
        {
            return BadRequest(new
            {
                message = "Mode must be Test, Live or All."
            });
        }

        var query = _db.CmsSubscriptionDisputes.AsNoTracking();

        if (mode != "All")
            query = query.Where(x => x.Mode == mode);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status);

        var rows = await query
            .OrderByDescending(x => x.CreatedAt)
            .Take(500)
            .Select(x => new
            {
                x.Id,
                x.SubscriptionPurchaseId,
                x.GatewayDisputeId,
                x.GatewayPaymentId,
                x.Amount,
                x.Currency,
                x.Reason,
                x.Status,
                x.EvidenceDueBy,
                x.EvidenceDocumentIdsJson,
                x.Provider,
                x.OriginalPaymentVerified,
                x.GatewayDisputeVerified,
                x.RequiresManualReview,
                x.FinancialImpactApplied,
                x.Mode,
                x.CreatedAt,
                x.UpdatedAt,
                x.ClosedAt
            })
            .ToListAsync();

        return Ok(new
        {
            paymentDomain = "CMS_SUBSCRIPTIONS",
            disputes = rows,
            gatewayActionsEnabled = false,
            financialPostingEnabled = false
        });
    }
}