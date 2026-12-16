using System;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// Caller must authorize hospital, invoice and branch access.
// All invoice payment writers share reservations and link-order allocation/cancellation
// verify gateway transactions before confirming payment or releasing reservations.
public sealed class HospitalPaymentLinkService
{
    private readonly AppDbContext _db;
    private readonly HospitalCashfreeGatewayService _gateway;
    private readonly IConfiguration _config;
    private readonly HospitalPaymentAllocationService _allocation;
    private readonly HospitalPaymentOrderService? _orderService;
    private readonly ILogger<HospitalPaymentLinkService> _logger;
    private readonly IHostEnvironment? _environment;

    public HospitalPaymentLinkService(AppDbContext db,
        HospitalCashfreeGatewayService gateway, IConfiguration config,
        ILogger<HospitalPaymentLinkService> logger, HospitalPaymentAllocationService allocation,
        HospitalPaymentOrderService? orderService = null,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _config = config;
        _logger = logger;
        _allocation = allocation;
        _orderService = orderService;
        _environment = environment;
    }

    private bool IsFinancialEnvironmentAllowed(string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_config, _db, mode, _environment);

    private bool Enabled => _config.GetValue<bool>("Payments:HospitalPaymentLinks:Enabled");
    private static IActionResult Error(int code, string message, long? id = null) =>
        new ObjectResult(new { message, paymentLinkId = id }) { StatusCode = code };
    private static string? Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() :
              v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;
    private static bool MoneyEquals(JsonElement obj, string key, decimal expected) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var v) &&
        v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var amount) && amount == expected;
    private static bool ValidKey(string key) => !string.IsNullOrWhiteSpace(key) && key.Length <= 100 &&
        key.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
            (c >= '0' && c <= '9') || c == '-' || c == '_');
    private static bool Cancelled(Billing bill) => bill.Status is "Cancelled" or "Canceled" or "Voided";
    private static IActionResult Response(HospitalPaymentLink link, bool reused) => new OkObjectResult(new
    {
        paymentLinkId = link.Id,
        link.BillingId,
        link.Amount,
        link.Currency,
        paymentLinkUrl = link.IsActive ? link.GatewayPaymentLinkUrl : null,
        link.Status,
        link.Mode,
        isSandbox = PaymentModePolicy.IsTestMode(link.Mode),
        link.ExpiresAtUtc,
        link.GatewayExpiresAtUtc,
        paymentConfirmed = false,
        reused
    });

    public async Task<IActionResult> CreateAsync(int hospitalId, Billing bill, decimal? amount,
        string idempotencyKey, int expiryHours, string? purpose, int? userId,
        CancellationToken cancellationToken)
    {
        var ct = cancellationToken;
        if (hospitalId <= 0 || bill == null || bill.HospitalId != hospitalId) return new ForbidResult();
        if (!Enabled) return Error(503, "Hosted payment links are disabled until shared reservations and reconciliation are verified.");
        if (!ValidKey(idempotencyKey) || expiryHours is < 1 or > 168 ||
            (amount.HasValue && (amount.Value <= 0 || decimal.Round(amount.Value, 2) != amount.Value)))
            return Error(400, "Invalid amount, expiry or idempotency key.");
        purpose = string.IsNullOrWhiteSpace(purpose) ? "Hospital invoice payment" : purpose.Trim();
        if (purpose.Length > 300) return Error(400, "Payment purpose is too long.");
        var patient = await _db.Patients.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == bill.PatientId && x.HospitalId == hospitalId, ct);
        var phone = patient?.Phone?.Trim() ?? "";
        if (phone.StartsWith("+91")) phone = phone[3..].Trim();
        if (phone.Length != 10 || phone.Any(c => c < '0' || c > '9'))
            return Error(400, "A valid patient phone number is required.");

        var prepareError = await PrepareInvoiceBalanceForNewLinkAsync(
            hospitalId, bill, amount, idempotencyKey, ct);
        if (prepareError != null) return prepareError;

        HospitalPaymentLink link;
        await using (var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var current = (await _db.Billings.FromSqlInterpolated(
                $"SELECT * FROM Billings WHERE Id = {bill.Id} AND HospitalId = {hospitalId} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct))
                .SingleOrDefault();
            if (current == null || current.BranchId != bill.BranchId || current.PatientId != bill.PatientId ||
                current.TotalAmount != bill.TotalAmount || Cancelled(current) || current.TotalAmount <= 0)
                return Error(409, "Invoice changed or is not payable.");
            var prior = await _db.HospitalPaymentLinks.AsNoTracking().Where(x =>
                x.HospitalId == hospitalId && x.IdempotencyKey == idempotencyKey).Take(2).ToListAsync(ct);
            if (prior.Count > 1) return Error(409, "Duplicate payment link identities require review.");
            if (prior.Count == 1)
            {
                var old = prior[0];
                if (old.Provider != "Cashfree" || old.BillingId != bill.Id || old.BranchId != bill.BranchId ||
                    old.PatientId != bill.PatientId || (amount.HasValue && old.Amount != amount) ||
                    old.Purpose != purpose || old.ExpiresAtUtc != old.CreatedAtUtc.AddHours(expiryHours))
                    return Error(409, "Idempotency key belongs to another request.");
                if (!ValidLink(old) || !IsFinancialEnvironmentAllowed(old.Mode))
                    return Error(409, "Existing link belongs to an incompatible financial environment.", old.Id);
                return Response(old, true);
            }
            var merchant = await _db.HospitalMerchantSettings.AsNoTracking().SingleOrDefaultAsync(x => x.HospitalId == hospitalId, ct);
            if (merchant == null || merchant.Provider != "Cashfree" || !merchant.IsEnabled || !merchant.IsCredentialVerified ||
                !PaymentModePolicy.IsValidMode(merchant.Mode))
                return Error(409, "Hospital Cashfree merchant is not eligible.");
            if (!IsFinancialEnvironmentAllowed(merchant.Mode))
                return Error(409, "Merchant mode does not match the configured financial database environment.");
            if (await _db.HospitalPaymentOrders.AsNoTracking().AnyAsync(x =>
                    x.HospitalId == hospitalId && x.BillingId == bill.Id && x.Mode != merchant.Mode, ct) ||
                await _db.HospitalPaymentTransactions.AsNoTracking().AnyAsync(x =>
                    x.HospitalId == hospitalId && x.BillingId == bill.Id && x.Mode != merchant.Mode, ct) ||
                await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x =>
                    x.HospitalId == hospitalId && x.BillingId == bill.Id && x.Mode != merchant.Mode, ct))
                return Error(409, "Invoice contains payment records from another gateway environment.");
            var credential = await _db.CashfreeMerchantCredentials.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                x.HospitalId == hospitalId && x.MerchantType == "Hospital" && x.Mode == merchant.Mode &&
                x.IsActive && x.IsVerified && x.RetiredAt == null, ct);
            if (credential == null || !credential.HasStoredCredentials() ||
                !PaymentModePolicy.IsModeAllowed(merchant.Mode, credential.Mode) || !credential.CanUseForNewPayments("Hospital", hospitalId, merchant.Mode))
                return Error(409, "Verified hospital credentials required.");
            if (await _db.CashfreeMerchantCredentials.AsNoTracking().AnyAsync(x =>
                    x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                    x.HospitalId == hospitalId && x.MerchantType == "Hospital" && x.Mode == merchant.Mode &&
                    x.RetiredAt == null && x.Version > credential.Version, ct))
                return Error(409, "A newer Cashfree credential is awaiting verification.");
            var (paid, refunded, orders, qrs, links, errorResult) =
                await ComputeInvoiceBalanceAsync(hospitalId, bill.Id, ct);
            if (errorResult != null) return errorResult;

            var outstanding = Math.Max(0m, current.TotalAmount - paid + refunded);
            if (outstanding <= 0m)
                return Error(409, "Invoice is already paid.");

            var totalReserved = orders + qrs + links;
            var available = Math.Round(outstanding - totalReserved, 2, MidpointRounding.AwayFromZero);
            var charge = amount ?? available;
            if (charge <= 0 || charge > available || decimal.Round(charge, 2) != charge)
                return new ConflictObjectResult(new
                {
                    message = "Amount exceeds unreserved invoice balance.",
                    paymentLinkId = (long?)null,
                    outstandingAmount = outstanding,
                    reservedAmount = totalReserved,
                    reservedOrderAmount = orders,
                    reservedQrAmount = qrs,
                    reservedPaymentLinkAmount = links,
                    availableAmount = Math.Max(0m, available)
                });
            var key = Guid.NewGuid();
            var now = DateTime.UtcNow;
            // Hosted links do not use the legacy public-token endpoint. Store a
            // random non-recoverable hash to satisfy its existing required field.
            link = new HospitalPaymentLink
            {
                HospitalId = hospitalId,
                BillingId = bill.Id,
                BranchId = bill.BranchId,
                PatientId = bill.PatientId,
                Provider = "Cashfree",
                Mode = merchant.Mode,
                CashfreeCredentialId = credential.Id,
                TokenHash = Convert.ToHexString(SHA256.HashData(RandomNumberGenerator.GetBytes(32))).ToLowerInvariant(),
                GatewayLinkId = "hl_" + key.ToString("N"),
                GatewayIdempotencyKey = key,
                IdempotencyKey = idempotencyKey,
                Amount = charge,
                Currency = "INR",
                Purpose = purpose,
                Status = HospitalPaymentLink.StatusCreating,
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddHours(expiryHours),
                CreatedByUserId = userId,
                GatewayRequestedAtUtc = now,
                UpdatedAtUtc = now
            };
            _db.HospitalPaymentLinks.Add(link);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        _db.Entry(link).State = EntityState.Detached;
        try
        {
            var remote = await _gateway.CreatePaymentLinkAsync(hospitalId, link.Mode!, link.GatewayLinkId!,
                link.Amount!.Value, phone, purpose, new DateTimeOffset(link.ExpiresAtUtc, TimeSpan.Zero),
                link.CashfreeCredentialId!.Value, link.GatewayIdempotencyKey!.Value, ct);
            var url = Text(remote, "link_url");
            var cfId = Text(remote, "cf_link_id");
            var status = Text(remote, "link_status");
            if (Text(remote, "link_id") != link.GatewayLinkId || Text(remote, "link_currency") != "INR" ||
                !MoneyEquals(remote, "link_amount", link.Amount.Value) || status != "ACTIVE" ||
                string.IsNullOrWhiteSpace(cfId) || cfId.Length > 150 || url == null || url.Length > 2048 ||
                !Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != "https" ||
                !DateTimeOffset.TryParse(Text(remote, "link_expiry_time"), out var expiry) || expiry <= DateTimeOffset.UtcNow)
                throw new InvalidOperationException("Invalid hosted link response.");
            var now = DateTime.UtcNow;
            var expiryUtc = expiry.UtcDateTime;
            var changed = await _db.HospitalPaymentLinks.Where(x => x.Id == link.Id && x.HospitalId == hospitalId &&
                x.Status == HospitalPaymentLink.StatusCreating && x.GatewayLinkId == link.GatewayLinkId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CfLinkId, cfId)
                    .SetProperty(x => x.GatewayPaymentLinkUrl, url).SetProperty(x => x.GatewayStatus, status)
                    .SetProperty(x => x.GatewayExpiresAtUtc, expiryUtc).SetProperty(x => x.GatewayCreatedAtUtc, now)
                    .SetProperty(x => x.UpdatedAtUtc, now).SetProperty(x => x.Status, HospitalPaymentLink.StatusActive), ct);
            if (changed != 1) return Error(409, "Link state changed; reconcile before retrying.", link.Id);
            var saved = await _db.HospitalPaymentLinks.AsNoTracking().SingleAsync(x => x.Id == link.Id && x.HospitalId == hospitalId, ct);
            return Response(saved, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Hosted link creation uncertain. HospitalId={HospitalId}, LinkId={LinkId}", hospitalId, link.Id);
            // Creating remains reserved. Never retry with a different remote ID.
            return Error(502, "Link creation uncertain; reconcile existing link before retrying.", link.Id);
        }
    }

    private static bool ValidLink(HospitalPaymentLink link) =>
        link.Provider == "Cashfree" && link.CashfreeCredentialId is > 0 &&
        PaymentModePolicy.IsValidMode(link.Mode) && !string.IsNullOrWhiteSpace(link.GatewayLinkId) &&
        link.Amount is > 0m && link.Currency == "INR";

    private static bool MatchesRemote(HospitalPaymentLink link, JsonElement remote) =>
        Text(remote, "link_id") == link.GatewayLinkId &&
        Text(remote, "link_currency") == "INR" && MoneyEquals(remote, "link_amount", link.Amount!.Value) &&
        (link.CfLinkId == null || Text(remote, "cf_link_id") == link.CfLinkId) &&
        remote.TryGetProperty("link_partial_payments", out var partial) && partial.ValueKind == JsonValueKind.False;

    private static bool SameIdentity(HospitalPaymentLink a, HospitalPaymentLink b) =>
        a.Id == b.Id && a.HospitalId == b.HospitalId && a.BillingId == b.BillingId &&
        a.BranchId == b.BranchId && a.PatientId == b.PatientId && a.Provider == b.Provider &&
        a.Mode == b.Mode && a.CashfreeCredentialId == b.CashfreeCredentialId &&
        a.GatewayLinkId == b.GatewayLinkId && a.CfLinkId == b.CfLinkId &&
        a.Amount == b.Amount && a.Currency == b.Currency;

    public async Task<IActionResult> ReconcileAsync(int hospitalId, long linkId, CancellationToken cancellationToken)
    {
        var ct = cancellationToken;
        if (hospitalId <= 0) return new ForbidResult();
        if (linkId <= 0) return Error(400, "Invalid link ID.");
        var link = await _db.HospitalPaymentLinks.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == linkId && x.HospitalId == hospitalId, ct);
        if (link == null) return Error(404, "Payment link not found.");
        if (!ValidLink(link)) return Error(409, "Missing verified Cashfree link identity.", linkId);
        if (!IsFinancialEnvironmentAllowed(link.Mode))
            return Error(409, "Link mode does not match the financial database environment.", linkId);
        try
        {
            var remote = await _gateway.FetchPaymentLinkAsync(hospitalId, link.Mode!, link.GatewayLinkId!,
                link.CashfreeCredentialId!.Value, ct);
            if (!MatchesRemote(link, remote)) return Error(409, "Gateway link identity mismatch.", linkId);
            var remoteStatus = Text(remote, "link_status");
            var verified = await _gateway.VerifyPaymentLinkPaymentAsync(hospitalId, link.Mode!,
                link.GatewayLinkId!, link.Amount!.Value, link.CashfreeCredentialId.Value, ct);
            if (verified == null)
            {
                if (remoteStatus == "ACTIVE" && link.Status == HospitalPaymentLink.StatusCreating)
                {
                    var recovered = await RecoverCreatedLinkMetadataAsync(hospitalId, link, remote, ct);
                    if (recovered == null)
                        return Error(409, "Link identity changed; manual review required.", linkId);
                    return Response(recovered, true);
                }

                if (remoteStatus is "EXPIRED" or "CANCELLED" && MoneyEquals(remote, "link_amount_paid", 0m))
                {
                    if (!await _gateway.AreAllPaymentLinkOrdersUnpaidAsync(
                            hospitalId, link.Mode!, link.GatewayLinkId!, link.CashfreeCredentialId.Value, ct))
                        return Error(409, "Gateway link has pending or paid order attempts; reservation retained.", linkId);

                    var releaseStatus = remoteStatus == "EXPIRED"
                        ? HospitalPaymentLink.StatusExpired
                        : HospitalPaymentLink.StatusCancelled;
                    return await ReleaseUnusedLinkReservationAsync(
                        hospitalId, link, releaseStatus, remoteStatus, null, null, ct);
                }

                return Error(409, "No unique verified successful payment. Reservation retained.", linkId);
            }
            if (verified.Amount != link.Amount || verified.Currency != "INR")
                return Error(409, "Linked payment amount or currency mismatch.", linkId);

            // Persist the provider order mapping before invoking the existing allocator.
            // Both reservations remain counted until finalization; no early release.
            long orderId;
            await using (var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
            {
                var bill = (await _db.Billings.FromSqlInterpolated(
                    $"SELECT * FROM Billings WHERE Id = {link.BillingId} AND HospitalId = {hospitalId} FOR UPDATE")
                    .AsNoTracking().ToListAsync(ct))
                    .SingleOrDefault();
                var current = (await _db.HospitalPaymentLinks.FromSqlInterpolated(
                    $"SELECT * FROM HospitalPaymentLinks WHERE Id = {linkId} AND HospitalId = {hospitalId} FOR UPDATE")
                    .ToListAsync(ct))
                    .Single();
                await _db.Entry(current).ReloadAsync(ct);
                if (!SameIdentity(link, current) || bill == null || bill.PatientId != link.PatientId ||
                    bill.BranchId != link.BranchId || Cancelled(bill) || current.Status == "Cancelled" ||
                    (current.GatewayOrderId != null && current.GatewayOrderId != verified.GatewayOrderId) ||
                    (current.GatewayPaymentId != null && current.GatewayPaymentId != verified.GatewayPaymentId))
                    return Error(409, "Link or invoice changed; manual review required.", linkId);
                var candidates = await _db.HospitalPaymentOrders.AsNoTracking().Where(x =>
                    x.GatewayOrderId == verified.GatewayOrderId || x.GatewayPaymentId == verified.GatewayPaymentId)
                    .Take(2).ToListAsync(ct);
                if (candidates.Count > 1 || await _db.HospitalPaymentLinks.AnyAsync(x => x.Id != linkId &&
                    (x.GatewayOrderId == verified.GatewayOrderId || x.GatewayPaymentId == verified.GatewayPaymentId), ct))
                    return Error(409, "Conflicting linked payment identity.", linkId);
                if (candidates.Count == 0)
                {
                    if (current.HospitalPaymentOrderId.HasValue || current.Status == "Paid")
                        return Error(409, "Existing order mapping missing.", linkId);
                    var order = new HospitalPaymentOrder
                    {
                        HospitalId = hospitalId,
                        BillingId = bill.Id,
                        BranchId = bill.BranchId,
                        PatientId = bill.PatientId,
                        Amount = verified.Amount,
                        Currency = "INR",
                        Mode = link.Mode!,
                        CashfreeCredentialId = link.CashfreeCredentialId,
                        GatewayOrderId = verified.GatewayOrderId,
                        CfOrderId = verified.CfOrderId,
                        GatewayPaymentId = verified.GatewayPaymentId,
                        Status = "Pending"
                    };
                    _db.HospitalPaymentOrders.Add(order);
                    await _db.SaveChangesAsync(ct);
                    orderId = order.Id;
                }
                else
                {
                    var order = candidates[0];
                    if (current.HospitalPaymentOrderId != order.Id || order.HospitalId != hospitalId ||
                        order.BillingId != bill.Id || order.BranchId != bill.BranchId || order.PatientId != bill.PatientId ||
                        order.CashfreeCredentialId != link.CashfreeCredentialId || order.Mode != link.Mode ||
                        order.Currency != "INR" || order.Amount != verified.Amount ||
                        order.GatewayOrderId != verified.GatewayOrderId || order.CfOrderId != verified.CfOrderId ||
                        order.GatewayPaymentId != verified.GatewayPaymentId || order.Status is not ("Pending" or "Captured"))
                        return Error(409, "Existing order does not belong to this link.", linkId);
                    orderId = order.Id;
                }
                current.HospitalPaymentOrderId = orderId;
                current.GatewayOrderId = verified.GatewayOrderId;
                current.GatewayPaymentId = verified.GatewayPaymentId;
                current.UpdatedAtUtc = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            _db.ChangeTracker.Clear();
            // Independent gateway verification and atomic invoice allocation.
            await _allocation.AllocateOrderAsync(hospitalId, orderId, verified.GatewayPaymentId, ct);
            _db.ChangeTracker.Clear();
            await using var finalTx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var final = (await _db.HospitalPaymentLinks.FromSqlInterpolated(
                $"SELECT * FROM HospitalPaymentLinks WHERE Id = {linkId} AND HospitalId = {hospitalId} FOR UPDATE")
                .ToListAsync(ct))
                .Single();
            if (!SameIdentity(link, final) || final.HospitalPaymentOrderId != orderId ||
                final.GatewayPaymentId != verified.GatewayPaymentId || final.GatewayOrderId != verified.GatewayOrderId ||
                final.Status == "Cancelled") return Error(409, "Link mapping changed; review required.", linkId);
            var captures = await _db.HospitalPaymentTransactions.AsNoTracking().Where(x =>
                x.GatewayPaymentId == verified.GatewayPaymentId).Take(2).ToListAsync(ct);
            var ledgers = await _db.BillingPaymentTransactions.AsNoTracking().Where(x =>
                x.PaymentMethod == "Cashfree" && x.ReferenceNumber == verified.GatewayPaymentId).Take(2).ToListAsync(ct);
            var capturedOrder = await _db.HospitalPaymentOrders.AsNoTracking().SingleAsync(x => x.Id == orderId && x.HospitalId == hospitalId, ct);
            if (captures.Count != 1 || ledgers.Count != 1 || capturedOrder.Status != "Captured" ||
                capturedOrder.GatewayPaymentId != verified.GatewayPaymentId || capturedOrder.GatewayOrderId != verified.GatewayOrderId ||
                capturedOrder.Amount != verified.Amount || capturedOrder.BillingId != link.BillingId ||
                capturedOrder.BranchId != link.BranchId || capturedOrder.PatientId != link.PatientId ||
                capturedOrder.Mode != link.Mode || capturedOrder.Currency != "INR" ||
                capturedOrder.CashfreeCredentialId != link.CashfreeCredentialId)
                return Error(409, "Allocation not confirmed. Reservation retained.", linkId);
            var c = captures[0]; var l = ledgers[0];
            if (c.HospitalId != hospitalId || c.BillingId != link.BillingId || c.HospitalPaymentOrderId != orderId ||
                c.HospitalPaymentQrId != null || c.PaymentSource != "Order" || c.Status != "Captured" ||
                c.GatewayOrderId != verified.GatewayOrderId || c.Mode != link.Mode || c.Amount != verified.Amount ||
                c.BillingPaymentTransactionId != l.Id || l.HospitalId != hospitalId || l.BillingId != link.BillingId ||
                l.BranchId != link.BranchId || l.Amount != verified.Amount || l.Status != "Paid")
                return Error(409, "Financial ledger mismatch. Reservation retained.", linkId);
            final.HospitalPaymentTransactionId = c.Id;
            final.PaidAmount = verified.Amount;
            final.PaidAtUtc ??= DateTime.UtcNow;
            final.Status = HospitalPaymentLink.StatusPaid;
            final.GatewayStatus = "PAID";
            final.RequiresManualReview = false;
            final.ReconciliationNotes = null;
            final.ReconciledAtUtc = final.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            await finalTx.CommitAsync(ct);
            return new OkObjectResult(new
            {
                paymentLinkId = linkId,
                status = "Paid",
                mode = link.Mode,
                isSandbox = PaymentModePolicy.IsTestMode(link.Mode),
                paymentConfirmed = true,
                financialAllocationCompleted = true,
                realPaymentConfirmed = PaymentModePolicy.IsLiveMode(link.Mode),
                orderId,
                gatewayPaymentId = verified.GatewayPaymentId
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogError(ex, "Hosted link reconciliation uncertain. HospitalId={HospitalId}, LinkId={LinkId}", hospitalId, linkId);
            return Error(502, "Link reconciliation uncertain. Check existing records before retrying.", linkId);
        }
    }

    public async Task<IActionResult> RevokeAsync(int hospitalId, long linkId, int? userId,
        string? reason, CancellationToken cancellationToken)
    {
        var ct = cancellationToken;
        if (hospitalId <= 0) return new ForbidResult();
        if (linkId <= 0 || reason?.Length > 300) return Error(400, "Invalid link ID or reason.");
        var link = await _db.HospitalPaymentLinks.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == linkId && x.HospitalId == hospitalId, ct);
        if (link == null) return Error(404, "Payment link not found.");
        if (!ValidLink(link) || link.GatewayIdempotencyKey is null || link.GatewayIdempotencyKey == Guid.Empty ||
            link.Status == "Paid" || link.HospitalPaymentOrderId.HasValue)
            return Error(409, "Link requires reconciliation or refund before cancellation.", linkId);
        if (!IsFinancialEnvironmentAllowed(link.Mode))
            return Error(409, "Link mode does not match the financial database environment.", linkId);
        try
        {
            var remote = await _gateway.FetchPaymentLinkAsync(hospitalId, link.Mode!, link.GatewayLinkId!, link.CashfreeCredentialId!.Value, ct);
            if (!MatchesRemote(link, remote)) return Error(409, "Gateway identity mismatch.", linkId);
            var remoteStatus = Text(remote, "link_status");
            if (remoteStatus == "EXPIRED")
            {
                if (!MoneyEquals(remote, "link_amount_paid", 0m))
                    return Error(409, "Expired payment link shows paid amount; reconcile first.", linkId);
                if (!await _gateway.AreAllPaymentLinkOrdersUnpaidAsync(
                        hospitalId, link.Mode!, link.GatewayLinkId!, link.CashfreeCredentialId.Value, ct))
                    return Error(409, "Expired payment link has pending or paid attempts; reservation retained.", linkId);
                return await ReleaseUnusedLinkReservationAsync(
                    hospitalId, link, HospitalPaymentLink.StatusExpired, "EXPIRED", userId, reason, ct);
            }

            // Separate deterministic mutation key; cancellation retries use the same key.
            var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("cancel-link:" + link.GatewayIdempotencyKey.Value.ToString("N")));
            var cancelled = await _gateway.CancelPaymentLinkAsync(hospitalId, link.Mode!, link.GatewayLinkId!,
                link.CashfreeCredentialId.Value, new Guid(hash.AsSpan(0, 16)), ct);
            if (!MatchesRemote(link, cancelled) || Text(cancelled, "link_status") != "CANCELLED" ||
                !MoneyEquals(cancelled, "link_amount_paid", 0m))
                return Error(409, "Cancellation not confirmed.", linkId);
            if (!await _gateway.AreAllPaymentLinkOrdersUnpaidAsync(
                    hospitalId, link.Mode!, link.GatewayLinkId!, link.CashfreeCredentialId.Value, ct))
                return Error(409, "Gateway cancelled link but linked orders have active or successful attempts. Reservation retained.", linkId);

            return await ReleaseUnusedLinkReservationAsync(
                hospitalId, link, HospitalPaymentLink.StatusCancelled, "CANCELLED", userId, reason, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (InvalidOperationException ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex, "Hosted link cancellation rejected. HospitalId={HospitalId}, LinkId={LinkId}", hospitalId, linkId);
            return Error(409, ex.Message, linkId);
        }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex, "Hosted link cancellation uncertain. HospitalId={HospitalId}, LinkId={LinkId}", hospitalId, linkId);
            return Error(502, "Cancellation uncertain. Reconcile before retrying.", linkId);
        }
    }

    private async Task<HospitalPaymentLink?> RecoverCreatedLinkMetadataAsync(
        int hospitalId, HospitalPaymentLink link, JsonElement remote, CancellationToken ct)
    {
        var cfId = Text(remote, "cf_link_id");
        var url = Text(remote, "link_url");
        if (string.IsNullOrWhiteSpace(cfId) || cfId.Length > 150 ||
            url == null || url.Length > 2048 ||
            !Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != "https" ||
            !DateTimeOffset.TryParse(Text(remote, "link_expiry_time"), out var expiry))
            return null;

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = (await _db.HospitalPaymentLinks.FromSqlInterpolated(
            $"SELECT * FROM HospitalPaymentLinks WHERE Id = {link.Id} AND HospitalId = {hospitalId} FOR UPDATE")
            .ToListAsync(ct))
            .Single();
        await _db.Entry(current).ReloadAsync(ct);
        if (!SameIdentity(link, current) || current.Status != HospitalPaymentLink.StatusCreating)
            return null;

        var now = DateTime.UtcNow;
        current.CfLinkId = cfId;
        current.GatewayPaymentLinkUrl = url;
        current.GatewayStatus = "ACTIVE";
        current.GatewayExpiresAtUtc = expiry.UtcDateTime;
        current.GatewayCreatedAtUtc ??= now;
        current.Status = HospitalPaymentLink.StatusActive;
        current.LastGatewayCheckAtUtc = now;
        current.UpdatedAtUtc = now;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return current;
    }

    private async Task<IActionResult> ReleaseUnusedLinkReservationAsync(
        int hospitalId, HospitalPaymentLink link, string targetStatus, string gatewayStatus,
        int? userId, string? reason, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = (await _db.HospitalPaymentLinks.FromSqlInterpolated(
            $"SELECT * FROM HospitalPaymentLinks WHERE Id = {link.Id} AND HospitalId = {hospitalId} FOR UPDATE")
            .ToListAsync(ct))
            .Single();
        await _db.Entry(current).ReloadAsync(ct);
        if (!SameIdentity(link, current) || current.Status == HospitalPaymentLink.StatusPaid ||
            current.HospitalPaymentOrderId.HasValue || current.HospitalPaymentTransactionId.HasValue ||
            current.GatewayOrderId != null || current.GatewayPaymentId != null)
            return Error(409, "Link changed or already has a payment mapping. Reservation retained.", link.Id);

        var now = DateTime.UtcNow;
        current.Status = targetStatus;
        current.GatewayStatus = gatewayStatus;
        current.ReconciledAtUtc = now;
        current.LastGatewayCheckAtUtc = now;
        current.UpdatedAtUtc = now;
        if (targetStatus == HospitalPaymentLink.StatusCancelled)
        {
            current.GatewayCancelledAtUtc ??= now;
            current.RevokedAtUtc ??= now;
        }
        if (userId.HasValue)
        {
            current.RevokedAtUtc ??= now;
            current.RevokedByUserId ??= userId;
        }
        if (!string.IsNullOrWhiteSpace(reason))
            current.RevocationReason ??= reason;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new OkObjectResult(new
        {
            paymentLinkId = link.Id,
            status = targetStatus,
            paymentConfirmed = false,
            reservationReleased = true,
            message = targetStatus == HospitalPaymentLink.StatusExpired
                ? "Expired payment link verified with no successful payment; reservation released."
                : "Cancelled payment link verified with no successful payment; reservation released."
        });
    }

    private async Task<(decimal Paid, decimal Refunded, decimal Orders, decimal Qrs, decimal Links, IActionResult? ErrorResult)>
        ComputeInvoiceBalanceAsync(int hospitalId, int billingId, CancellationToken ct)
    {
        var paid = await _db.BillingPaymentTransactions.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.BillingId == billingId && x.Status == "Paid")
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        var refunded = await _db.HospitalPaymentRefunds.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.BillingId == billingId &&
                (x.Status == "processed" || x.Status == "SUCCESS"))
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;

        // Disputed invoices require separate financial review.
        if (await _db.HospitalPaymentDisputes.AsNoTracking().AnyAsync(x =>
            x.HospitalId == hospitalId && x.Transaction.BillingId == billingId && x.Status != "Won", ct))
            return (0m, 0m, 0m, 0m, 0m, Error(409, "Invoice has a dispute requiring review."));

        // Do not release uncertain reservations based on local expiry alone.
        var orders = await _db.HospitalPaymentOrders.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.BillingId == billingId &&
                x.Status != "Captured" && x.Status != "Cancelled")
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        var qrs = await _db.HospitalPaymentQrs.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.BillingId == billingId &&
                (x.Status == "Active" || x.Status == "Creating" || x.Status == "ReviewRequired"))
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        var linkRows = HospitalPaymentLink.ActiveCashfreeReservations(_db.HospitalPaymentLinks, hospitalId, billingId);

        if (await linkRows.AnyAsync(x => x.Amount == null || x.Amount <= 0m || x.Currency != "INR", ct))
            return (0m, 0m, 0m, 0m, 0m, Error(409, "Payment link reservation requires reconciliation."));

        var links = await linkRows.SumAsync(x => x.Amount, ct) ?? 0m;

        // A paid link is excluded only after its allocation has been recorded.
        if (await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x =>
            x.HospitalId == hospitalId && x.BillingId == billingId &&
            x.Provider == "Cashfree" && x.Status == "Paid" &&
            (x.Amount == null || x.Amount <= 0m || x.PaidAmount != x.Amount ||
             x.PaidAtUtc == null || x.HospitalPaymentOrderId == null ||
             x.HospitalPaymentTransactionId == null || x.GatewayPaymentId == null ||
             !_db.HospitalPaymentTransactions.Any(t =>
                t.Id == x.HospitalPaymentTransactionId && t.HospitalId == hospitalId &&
                t.BillingId == billingId && t.HospitalPaymentOrderId == x.HospitalPaymentOrderId &&
                t.GatewayPaymentId == x.GatewayPaymentId && t.Status == "Captured" &&
                t.Mode == x.Mode && t.Amount == x.Amount && _db.BillingPaymentTransactions.Any(l =>
                    l.Id == t.BillingPaymentTransactionId && l.HospitalId == hospitalId &&
                    l.BillingId == billingId && l.PaymentMethod == "Cashfree" &&
                    l.ReferenceNumber == t.GatewayPaymentId && l.Status == "Paid" &&
                    l.Amount == t.Amount))), ct))
            return (0m, 0m, 0m, 0m, 0m, Error(409, "Paid payment link requires ledger reconciliation."));

        if (paid < 0 || refunded < 0 || refunded > paid || orders < 0 || qrs < 0 || links < 0)
            return (0m, 0m, 0m, 0m, 0m, Error(409, "Invoice balances require review."));

        return (paid, refunded, orders, qrs, links, null);
    }

    private async Task<IActionResult?> PrepareInvoiceBalanceForNewLinkAsync(
        int hospitalId, Billing bill, decimal? amount, string idempotencyKey, CancellationToken ct)
    {
        if (await _db.HospitalPaymentLinks.AsNoTracking()
                .AnyAsync(x => x.HospitalId == hospitalId && x.IdempotencyKey == idempotencyKey, ct))
            return null;

        var merchant = await _db.HospitalMerchantSettings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.HospitalId == hospitalId, ct);
        if (merchant == null || merchant.Provider != "Cashfree" || !merchant.IsEnabled ||
            !merchant.IsCredentialVerified || !PaymentModePolicy.IsValidMode(merchant.Mode) ||
            !IsFinancialEnvironmentAllowed(merchant.Mode))
            return null;

        bool HasSufficientBalance(decimal paid, decimal refunded, decimal orders, decimal qrs, decimal links)
        {
            var outstanding = Math.Max(0m, bill.TotalAmount - paid + refunded);
            if (outstanding <= 0m) return true;
            var available = Math.Round(outstanding - (orders + qrs + links), 2, MidpointRounding.AwayFromZero);
            return amount.HasValue ? available >= amount.Value : available > 0m;
        }

        var (paid, refunded, orders, qrs, links, err) =
            await ComputeInvoiceBalanceAsync(hospitalId, bill.Id, ct);
        if (err != null || HasSufficientBalance(paid, refunded, orders, qrs, links))
            return null;

        // First reconcile any active/creating Cashfree links on this bill to recover
        // paid links or release expired/cancelled link reservations.
        var candidateLinkIds = await HospitalPaymentLink
            .ActiveCashfreeReservations(_db.HospitalPaymentLinks, hospitalId, bill.Id)
            .Where(x => x.CashfreeCredentialId > 0 && !string.IsNullOrWhiteSpace(x.GatewayLinkId))
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(ct);

        foreach (var candidateLinkId in candidateLinkIds)
        {
            _db.ChangeTracker.Clear();
            await ReconcileAsync(hospitalId, candidateLinkId, ct);
            _db.ChangeTracker.Clear();
        }

        (paid, refunded, orders, qrs, links, err) =
            await ComputeInvoiceBalanceAsync(hospitalId, bill.Id, ct);
        if (err != null || HasSufficientBalance(paid, refunded, orders, qrs, links))
            return null;

        if (_orderService == null)
            return null;

        // Verify or cleanly terminate unpaid checkout/QR orders that were left pending
        // on this invoice so any bill with stale pending orders can generate a payment link
        // without double collection. External Cashfree calls run outside SQL locks.
        var blockingOrders = await _db.HospitalPaymentOrders.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.BillingId == bill.Id &&
                x.Status != "Captured" && x.Status != "Cancelled")
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

        foreach (var order in blockingOrders)
        {
            if (order.BranchId != bill.BranchId || order.PatientId != bill.PatientId ||
                order.Mode != merchant.Mode || order.CashfreeCredentialId is null or <= 0 ||
                string.IsNullOrWhiteSpace(order.GatewayOrderId))
                continue;

            if (await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == order.Id, ct) ||
                await _db.HospitalPaymentTransactions.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == order.Id, ct))
                continue;

            JsonElement cfOrder;
            JsonElement cfPayments;
            try
            {
                cfOrder = await _gateway.FetchOrderAsync(
                    hospitalId, order.Mode, order.GatewayOrderId, order.CashfreeCredentialId.Value, ct);
                cfPayments = await _gateway.FetchOrderPaymentsAsync(
                    hospitalId, order.Mode, order.GatewayOrderId, order.CashfreeCredentialId.Value, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Unable to verify blocking payment order before creating payment link. HospitalId={HospitalId}, OrderId={OrderId}",
                    hospitalId, order.Id);
                continue;
            }

            var successPaymentId = cfPayments.EnumerateArray()
                .Where(p => Text(p, "payment_status") == "SUCCESS")
                .Select(p => Text(p, "cf_payment_id"))
                .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));

            if (!string.IsNullOrWhiteSpace(successPaymentId))
            {
                _db.ChangeTracker.Clear();
                await _allocation.AllocateOrderAsync(hospitalId, order.Id, successPaymentId, ct);
                _db.ChangeTracker.Clear();
                continue;
            }

            var cfOrderStatus = Text(cfOrder, "order_status");
            var hasLiveOrUncertainPayment = cfOrderStatus == "PAID" || cfPayments.EnumerateArray().Any(p =>
                Text(p, "payment_status") is not ("FAILED" or "USER_DROPPED" or "CANCELLED" or "VOID"));
            if (hasLiveOrUncertainPayment)
                continue;

            if (order.Status is "Pending" or "QrInitiating" or "QrIssued" or "Expired" or "Failed")
            {
                _db.ChangeTracker.Clear();
                var cancelResult = await _orderService.CancelUnpaidOrderAsync(hospitalId, bill, order, ct);
                _db.ChangeTracker.Clear();
                if (cancelResult is ObjectResult { StatusCode: 502 })
                    return Error(502, "Existing unpaid order cancellation outcome uncertain; check payment status before retrying.");
            }

            if (amount.HasValue)
            {
                (paid, refunded, orders, qrs, links, err) =
                    await ComputeInvoiceBalanceAsync(hospitalId, bill.Id, ct);
                if (err != null || HasSufficientBalance(paid, refunded, orders, qrs, links))
                    break;
            }
        }

        _db.ChangeTracker.Clear();
        return null;
    }
}
