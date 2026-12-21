using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Threading;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using AuthDemo.Models;
using System;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace AuthDemo.Controllers;

// =====================================================
// PAYMENTS - CMS OWNER SUBSCRIPTION PAYMENT APIS
//
// CMS owner collects subscription payments.
// Hospital patient billing is handled separately.
// =====================================================

public class VerifyCmsCashfreePaymentDto
{
    public int PurchaseId { get; set; }
    public string? OrderId { get; set; }
}

[ApiController]
[Route("api/cms/subscription-payments")]
public class CmsSubscriptionCashfreeController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CmsSubscriptionCashfreeService _gateway;
    private readonly ILogger<CmsSubscriptionCashfreeController> _logger;
    private readonly IConfiguration _configuration;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IHostEnvironment? _environment;

    public CmsSubscriptionCashfreeController(
        AppDbContext db,
        CmsSubscriptionCashfreeService gateway,
        ILogger<CmsSubscriptionCashfreeController> logger,
        IConfiguration configuration, IServiceScopeFactory? scopeFactory = null,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _logger = logger;
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _environment = environment;
    }

    private bool IsFinancialEnvironmentAllowed([NotNullWhen(true)] string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, _db, mode, _environment);

    private void AuditLiveSubscriptionAction(User admin, string action, string details)
    {
        var now = DateTime.UtcNow;
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = admin.Id,
            UserName = admin.Name ?? admin.Email ?? "Admin",
            Role = "Admin",
            ClinicId = admin.HospitalId,
            Action = action,
            SystemAction = details,
            IsLoginActivity = false,
            IpAddress = HttpContext?.Connection.RemoteIpAddress?.ToString(),
            Browser = Request?.Headers.UserAgent.ToString(),
            Timestamp = now,
            LoginTime = now
        });
    }

    // Best-effort dashboard delivery only after the financial commit.
    // A fresh scope prevents notification writes from affecting payment state.
    private async Task PublishSubscriptionPaymentAsync(int purchaseId)
    {
        if (_scopeFactory == null) return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var purchase = await db.SubscriptionPurchases.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == purchaseId, ct);
            if (purchase == null || !IsFinancialEnvironmentAllowed(purchase.GatewayMode) ||
                purchase.PaymentStatus != "Paid" || !purchase.IsGatewayPaymentVerified ||
                !purchase.GatewayVerifiedAt.HasValue || !purchase.PaidAt.HasValue ||
                purchase.CashfreeCredentialId is null or <= 0 || purchase.Amount <= 0m ||
                string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
                string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
                purchase.HospitalId is null or <= 0 ||
                purchase.PurchaseType is not ("Initial" or "Renewal" or "Upgrade"))
                return;

            var recipients = await db.Users.AsNoTracking()
                .Where(x => x.IsActive && (x.Role == "SuperAdmin" ||
                    (x.Role == "Admin" && x.Id == purchase.AdminUserId &&
                     x.HospitalId == purchase.HospitalId)))
                .Select(x => x.Id).Distinct().ToListAsync(ct);
            var title = purchase.GatewayMode == "Test" ? "TEST - Subscription payment received" : "Subscription payment received";
            // Stable text: activation may occur later, so do not include mutable status.
            var message = FormattableString.Invariant(
                $"Cashfree subscription payment INR {purchase.Amount:F2} recorded for hospital {purchase.HospitalId}, purchase {purchase.Id}.");
            if (purchase.GatewayMode == "Test") message = "Sandbox payment. No real money transferred. " + message;
            foreach (var userId in recipients)
            {
                var target = userId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (await db.Notifications.AnyAsync(x => x.PatientId == null &&
                    x.TargetUsers == target && x.TargetRoles == null &&
                    x.Title == title && x.Message == message, ct))
                    continue;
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
            _logger.LogWarning(ex, "Subscription payment committed; dashboard notification failed. PurchaseId={PurchaseId}", purchaseId);
        }
    }

    private int? CurrentUserId()
    {
        return int.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var id) ? id : null;
    }

    // Called while the purchase row is locked in a serializable transaction.
    // The captured gateway payment must have been independently verified first.
    private async Task<ClinicSubscription?> ActivateInitialSubscriptionAsync(
        SubscriptionPurchase purchase, int hospitalId, int adminId)
    {
        if (purchase.PurchaseType != "Initial" || purchase.HospitalId != hospitalId ||
            purchase.AdminUserId != adminId || purchase.AdminCreationStatus != "Created" ||
            purchase.PaymentStatus != "Paid" || !purchase.PaidAt.HasValue ||
            !purchase.IsGatewayPaymentVerified || !purchase.GatewayVerifiedAt.HasValue ||
            !IsFinancialEnvironmentAllowed(purchase.GatewayMode) ||
            string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
            string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
            !purchase.PurchasedIncludesCms || purchase.Amount <= 0 ||
            purchase.PurchasedMaxBranches < 1 || purchase.PurchasedDailyAppointmentLimit < 1 ||
            purchase.PurchasedDurationMonths is not (1 or 3 or 6 or 12))
            return null;

        if (!purchase.HasVerifiedCashfreePayment ||
            await _db.CmsSubscriptionRefunds.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id && x.Status != "failed") ||
            await _db.CmsSubscriptionDisputes.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id || x.GatewayPaymentId == purchase.GatewayPaymentId))
            return null;

        // A purchase cannot create two subscriptions. Never activate another
        // initial purchase when this clinic has already had a subscription.
        if (purchase.ActivatedAt.HasValue ||
            await _db.ClinicSubscriptions.AnyAsync(x => x.HospitalId == hospitalId))
            return null;

        if (!await _db.Hospitals.AnyAsync(x => x.Id == hospitalId) ||
            !await _db.SubscriptionPlans.AnyAsync(x => x.Id == purchase.SubscriptionPlanId))
            return null;

        var now = DateTime.UtcNow;
        var subscription = new ClinicSubscription
        {
            HospitalId = hospitalId,
            SubscriptionPlanId = purchase.SubscriptionPlanId,
            StartDate = now,
            EndDate = now.AddMonths(purchase.PurchasedDurationMonths),
            Amount = purchase.Amount,
            IncludesCms = purchase.PurchasedIncludesCms,
            IncludesLab = purchase.PurchasedIncludesLab,
            IncludesPharmacy = purchase.PurchasedIncludesPharmacy,
            PurchasedMaxBranches = purchase.PurchasedMaxBranches,
            PurchasedDailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            Status = "Active",
            CreatedByUserId = adminId,
            CreatedAt = now
        };
        _db.ClinicSubscriptions.Add(subscription);
        purchase.ActivatedAt = now;
        return subscription;
    }

    // =================================================
    // PAYMENTS - CREATE CMS SUBSCRIPTION ORDER
    // =================================================

    [HttpPost("create-order/{purchaseId:int}")]
    [HttpPost("{purchaseId:int}/resume")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CreateOrder(int purchaseId, [FromQuery] bool restart = false)
    {
        var userId = CurrentUserId();

        if (!userId.HasValue)
            return Unauthorized();

        var admin = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == userId.Value &&
                x.Role == "Admin" &&
                x.IsActive);

        if (admin == null)
            return Unauthorized();

        // Serialize order creation for this purchase.
        // Prevents simultaneous requests from creating duplicate payable orders
        // while preserving original order identity on network uncertainty.
        await using var orderTx = await _db.Database
            .BeginTransactionAsync(IsolationLevel.Serializable);

        var purchase = (await _db.SubscriptionPurchases
            .FromSqlInterpolated(
                $"SELECT * FROM SubscriptionPurchases WHERE Id = {purchaseId} FOR UPDATE")
            .ToListAsync())
            .SingleOrDefault();

        if (purchase == null)
            return NotFound();

        // =================================================
        // PAYMENTS - VERIFY HOSPITAL ADMIN OWNERSHIP
        // =================================================

        var isInitial = purchase.PurchaseType == "Initial";
        if (purchase.AdminUserId != admin.Id ||
            (!admin.HospitalId.HasValue || purchase.HospitalId != admin.HospitalId))
            return Forbid();

        if (!admin.EmailVerified) return StatusCode(403, new { message = "Verify your email before payment." });

        if (purchase.PurchaseType != "Initial" && purchase.PurchaseType != "Renewal" &&
            purchase.PurchaseType != "Upgrade")
        {
            return BadRequest(new
            {
                message = "Unsupported subscription purchase type."
            });
        }

        if (purchase.ActivatedAt.HasValue || purchase.PaymentStatus == "Paid" ||
            purchase.IsGatewayPaymentVerified)
        {
            return Conflict(new
            {
                message = "Purchase already paid or verified."
            });
        }

        // Resume only an unresolved, unpaid purchase. Never overwrite local payment evidence.
        if (!purchase.CanRequestPaymentResume || purchase.RazorpayCredentialId.HasValue)
            return Conflict(new
            {
                message = "Purchase requires reconciliation before payment.",
                purchaseId,
                lifecycleStatus = purchase.PurchaseLifecycleStatus
            });

        if (admin.MustChangePassword)
            return StatusCode(403, new { message = "Change your temporary password before payment." });

        // Do not start a new gateway order for an obsolete checkout. Existing orders
        // remain available for verification even if subscription eligibility changes.
        if (string.IsNullOrWhiteSpace(purchase.GatewayOrderId))
        {
            var hasHistory = await _db.ClinicSubscriptions.AsNoTracking()
                .AnyAsync(x => x.HospitalId == admin.HospitalId);
            if (isInitial == hasHistory)
                return Conflict(new { message = "Purchase type no longer matches clinic subscription history.", purchaseId });
            var now = DateTime.UtcNow;
            if (purchase.PurchaseType == "Upgrade" &&
                !await _db.ClinicSubscriptions.AsNoTracking().AnyAsync(x =>
                    x.Id == purchase.OriginalSubscriptionId && x.HospitalId == admin.HospitalId &&
                    x.Status == "Active" && x.StartDate <= now && x.EndDate > now && x.SupersededAt == null))
                return Conflict(new { message = "Original subscription is no longer eligible for upgrade.", purchaseId });
            if (await _db.SubscriptionPurchases.AsNoTracking().AnyAsync(x =>
                x.Id != purchase.Id && x.HospitalId == admin.HospitalId && x.ActivatedAt == null))
                return Conflict(new { message = "Another unresolved subscription purchase exists. Review existing purchases before payment.", purchaseId });
        }

        if (purchase.Amount <= 0 || decimal.Round(purchase.Amount, 2) != purchase.Amount)
        {
            return BadRequest(new
            {
                message = "Invalid subscription amount."
            });
        }

        var originalOrderId = purchase.GatewayOrderId;
        var reused = !string.IsNullOrWhiteSpace(originalOrderId);
        try
        {
            if (!reused)
            {
                var settings = await _db.CmsOwnerMerchantSettings.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == 1);
                if (settings == null || settings.Provider != "Cashfree" || !settings.IsEnabled || !settings.IsCredentialVerified ||
                    !PaymentModePolicy.IsValidMode(settings.Mode))
                {
                    await orderTx.RollbackAsync();
                    return Conflict(new { message = "CMS owner merchant is not ready." });
                }
                if (!IsFinancialEnvironmentAllowed(settings.Mode))
                {
                    await orderTx.RollbackAsync();
                    return Conflict(new { message = "Merchant mode does not match the financial database environment." });
                }
                try { purchase.CashfreeCredentialId = await _gateway.GetActiveCredentialIdAsync(settings.Mode); }
                catch (Exception)
                {
                    await orderTx.RollbackAsync();
                    return Conflict(new { message = "Verified CMS credentials unavailable." });
                }

                var now = DateTime.UtcNow;
                purchase.GatewayMode = settings.Mode;
                purchase.GatewayOrderId = $"cms-{Guid.NewGuid():N}";
                purchase.PaymentIdempotencyKey = Guid.NewGuid();
                purchase.PaymentStatus = "Pending";
                purchase.PaymentAttemptCount++;
                purchase.LastPaymentAttemptAt = now;

                _db.CmsSubscriptionPaymentAttempts.Add(new CmsSubscriptionPaymentAttempt
                {
                    SubscriptionPurchaseId = purchase.Id,
                    HospitalId = purchase.HospitalId,
                    AdminUserId = purchase.AdminUserId,
                    AttemptNumber = purchase.PaymentAttemptCount,
                    GatewayMode = purchase.GatewayMode,
                    CashfreeCredentialId = purchase.CashfreeCredentialId.Value,
                    GatewayOrderId = purchase.GatewayOrderId,
                    PaymentIdempotencyKey = purchase.PaymentIdempotencyKey.Value,
                    Amount = purchase.Amount,
                    Currency = "INR",
                    Status = "Pending",
                    Notes = "Initial Cashfree subscription order created.",
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });

                await _db.SaveChangesAsync();
            }

            if (purchase.CashfreeCredentialId is null or <= 0 ||
                purchase.PaymentIdempotencyKey is null || purchase.PaymentIdempotencyKey == Guid.Empty ||
                !PaymentModePolicy.IsValidMode(purchase.GatewayMode))
            {
                await orderTx.RollbackAsync();
                return Conflict(new { message = "Original order requires manual reconciliation." });
            }
            if (!IsFinancialEnvironmentAllowed(purchase.GatewayMode))
            {
                await orderTx.RollbackAsync();
                return Conflict(new { message = "Original order mode does not match the financial database environment." });
            }

            await orderTx.CommitAsync();
        }
        catch (Exception ex) when (IsConcurrencyOrLockConflict(ex))
        {
            try { await orderTx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            return Conflict(new
            {
                message = "Concurrent payment session update detected; verify or retry.",
                purchaseId,
                requiresReconciliation = true
            });
        }

        var mode = purchase.GatewayMode!;
        var orderId = purchase.GatewayOrderId!;
        var credentialId = purchase.CashfreeCredentialId.Value;
        var idempotencyKey = purchase.PaymentIdempotencyKey.Value;
        string cfId = "";
        string session = "";
        string gatewayOrderStatus = "ACTIVE";
        string gatewayTransactionStatus = "NONE";
        if (reused)
        {
            CmsSubscriptionCashfreeService.OrderInspectionResult inspection;
            try
            {
                // Always verify original order + all payment transactions with the original pinned credential.
                inspection = await _gateway.InspectOrderForResumeOrRestartAsync(
                    mode,
                    orderId,
                    purchase.Amount,
                    credentialId,
                    restartRequested: restart,
                    terminationIdempotencyKey: Guid.NewGuid());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CMS order requires reconciliation. PurchaseId={PurchaseId}, OrderId={OrderId}", purchaseId, orderId);
                return StatusCode(502, new { message = "Order outcome uncertain. Verify existing order before retrying.", purchaseId, orderId, requiresReconciliation = true });
            }

            gatewayOrderStatus = inspection.OrderStatus;
            gatewayTransactionStatus = inspection.GatewayTransactionStatus ?? "NONE";
            var txList = inspection.TransactionStatuses is { Count: > 0 }
                ? string.Join(",", inspection.TransactionStatuses)
                : "NONE";

            if (inspection.HasSuccessfulPayment)
            {
                _logger.LogInformation(
                    "CMS subscription resume/restart detected successful gateway payment; reconciling without replacement. PurchaseId={PurchaseId}, OrderId={OrderId}, LocalPaymentStatus={LocalPaymentStatus}, GatewayOrderStatus={GatewayOrderStatus}, TransactionStatuses={TransactionStatuses}, RestartRequested={RestartRequested}",
                    purchaseId, orderId, purchase.PaymentStatus, inspection.OrderStatus, txList, restart);

                if (!string.IsNullOrWhiteSpace(inspection.SuccessfulPaymentId) &&
                    !string.IsNullOrWhiteSpace(inspection.CfOrderId))
                {
                    var reconciled = await VerifyAndRecordCapturedPaymentCoreAsync(
                        admin,
                        purchase.Id,
                        orderId,
                        inspection.SuccessfulPaymentId,
                        inspection.CfOrderId,
                        mode,
                        credentialId,
                        purchase.Amount);

                    if (reconciled is OkObjectResult okVerified)
                    {
                        return Conflict(new
                        {
                            message = "Purchase already paid and verified on the existing Cashfree order. No replacement order was created.",
                            purchaseId,
                            orderId,
                            alreadyPaid = true,
                            paymentConfirmed = true,
                            paymentStatus = "Paid",
                            gatewayOrderStatus = inspection.OrderStatus,
                            gatewayTransactionStatus = inspection.GatewayTransactionStatus,
                            gatewayPaymentId = inspection.SuccessfulPaymentId,
                            requiresReconciliation = false,
                            canResumePayment = false,
                            canRestartPayment = false,
                            verification = okVerified.Value
                        });
                    }

                    return reconciled;
                }

                return Conflict(new
                {
                    message = inspection.ConflictReason ?? "Order already has a successful payment at Cashfree. Reconcile before retrying.",
                    purchaseId,
                    orderId,
                    gatewayOrderStatus = inspection.OrderStatus,
                    gatewayTransactionStatus = inspection.GatewayTransactionStatus,
                    alreadyPaid = true,
                    requiresReconciliation = true,
                    canResumePayment = false,
                    canRestartPayment = false
                });
            }

            if (inspection.HasPendingOrUncertainPayment || inspection.IsTerminationPending)
            {
                _logger.LogInformation(
                    "CMS subscription resume/restart blocked due to pending gateway state. PurchaseId={PurchaseId}, OrderId={OrderId}, LocalPaymentStatus={LocalPaymentStatus}, GatewayOrderStatus={GatewayOrderStatus}, TransactionStatuses={TransactionStatuses}, HasPendingTransaction={HasPendingTransaction}, IsTerminationPending={IsTerminationPending}, RestartRequested={RestartRequested}",
                    purchaseId, orderId, purchase.PaymentStatus, inspection.OrderStatus, txList, inspection.HasPendingOrUncertainPayment, inspection.IsTerminationPending, restart);

                return Conflict(new
                {
                    message = inspection.ConflictReason ?? "Order cannot be replaced until pending payment or termination is confirmed.",
                    purchaseId,
                    orderId,
                    gatewayOrderStatus = inspection.OrderStatus,
                    gatewayTransactionStatus = inspection.GatewayTransactionStatus,
                    hasPendingTransaction = inspection.HasPendingOrUncertainPayment,
                    isTerminationPending = inspection.IsTerminationPending,
                    requiresReconciliation = true,
                    canResumePayment = false,
                    canRestartPayment = false
                });
            }

            if (inspection.CanReuseActive)
            {
                _logger.LogInformation(
                    "CMS subscription order eligible for active reuse. PurchaseId={PurchaseId}, OrderId={OrderId}, LocalPaymentStatus={LocalPaymentStatus}, GatewayOrderStatus={GatewayOrderStatus}, TransactionStatuses={TransactionStatuses}",
                    purchaseId, orderId, purchase.PaymentStatus, inspection.OrderStatus, txList);

                cfId = inspection.CfOrderId!;
                session = inspection.PaymentSessionId!;
            }
            else if (inspection.CanReplaceTerminalUnpaid)
            {
                _logger.LogInformation(
                    "CMS subscription order confirmed terminal unpaid; rotating to replacement order. PurchaseId={PurchaseId}, PriorOrderId={PriorOrderId}, GatewayOrderStatus={GatewayOrderStatus}, TransactionStatuses={TransactionStatuses}, RestartRequested={RestartRequested}",
                    purchaseId, orderId, inspection.OrderStatus, txList, restart);

                var merchant = await _db.CmsOwnerMerchantSettings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1);
                if (merchant == null || merchant.Provider != "Cashfree" || !merchant.IsEnabled ||
                    !merchant.IsCredentialVerified || merchant.Mode != mode || !IsFinancialEnvironmentAllowed(mode))
                    return Conflict(new { message = "CMS owner merchant is not ready for replacement order.", purchaseId });

                int nextCredentialId;
                try { nextCredentialId = await _gateway.GetActiveCredentialIdAsync(mode); }
                catch (Exception) { return Conflict(new { message = "Verified CMS credentials unavailable." }); }

                _db.Entry(purchase).State = EntityState.Detached;
                await using var rotateTx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                try
                {
                    var rotating = (await _db.SubscriptionPurchases.FromSqlInterpolated(
                        $"SELECT * FROM SubscriptionPurchases WHERE Id = {purchaseId} FOR UPDATE").ToListAsync()).Single();
                    if (rotating.GatewayOrderId != orderId || rotating.CashfreeCredentialId != credentialId ||
                        rotating.GatewayMode != mode || rotating.Amount != purchase.Amount ||
                        rotating.AdminUserId != admin.Id || rotating.HospitalId != admin.HospitalId ||
                        !rotating.CanRequestPaymentResume || rotating.RazorpayCredentialId.HasValue ||
                        rotating.PaymentIdempotencyKey != idempotencyKey ||
                        rotating.ActivatedAt.HasValue || rotating.PaymentStatus == "Paid" ||
                        rotating.IsGatewayPaymentVerified)
                    {
                        await rotateTx.RollbackAsync();
                        _db.ChangeTracker.Clear();
                        return Conflict(new { message = "Purchase changed; verify payment status." });
                    }

                    var hasHistory = await _db.ClinicSubscriptions.AsNoTracking()
                        .AnyAsync(x => x.HospitalId == admin.HospitalId);
                    if (isInitial == hasHistory)
                    {
                        await rotateTx.RollbackAsync();
                        _db.ChangeTracker.Clear();
                        return Conflict(new { message = "Purchase type no longer matches clinic subscription history.", purchaseId });
                    }
                    var checkNow = DateTime.UtcNow;
                    if (rotating.PurchaseType == "Upgrade" &&
                        !await _db.ClinicSubscriptions.AsNoTracking().AnyAsync(x =>
                            x.Id == rotating.OriginalSubscriptionId && x.HospitalId == admin.HospitalId &&
                            x.Status == "Active" && x.StartDate <= checkNow && x.EndDate > checkNow && x.SupersededAt == null))
                    {
                        await rotateTx.RollbackAsync();
                        _db.ChangeTracker.Clear();
                        return Conflict(new { message = "Original subscription is no longer eligible for upgrade.", purchaseId });
                    }
                    if (await _db.SubscriptionPurchases.AsNoTracking().AnyAsync(x =>
                        x.Id != rotating.Id && x.HospitalId == admin.HospitalId && x.ActivatedAt == null))
                    {
                        await rotateTx.RollbackAsync();
                        _db.ChangeTracker.Clear();
                        return Conflict(new { message = "Another unresolved subscription purchase exists. Review existing purchases before payment.", purchaseId });
                    }

                    var priorOrderId = orderId;
                    orderId = $"cms-{Guid.NewGuid():N}";
                    idempotencyKey = Guid.NewGuid();
                    credentialId = nextCredentialId;

                    var oldAttempt = (await _db.CmsSubscriptionPaymentAttempts
                        .FromSqlInterpolated($"SELECT * FROM CmsSubscriptionPaymentAttempts WHERE GatewayOrderId = {priorOrderId} FOR UPDATE")
                        .ToListAsync())
                        .SingleOrDefault();
                    var rotateNow = DateTime.UtcNow;
                    var mappedTerminalStatus = inspection.OrderStatus switch
                    {
                        "TERMINATED" => "Terminated",
                        "EXPIRED" => "Expired",
                        "CANCELLED" => "Cancelled",
                        _ => "Superseded"
                    };
                    if (oldAttempt != null)
                    {
                        oldAttempt.CfOrderId ??= inspection.CfOrderId ?? rotating.CfOrderId;
                        oldAttempt.GatewayOrderStatus = inspection.OrderStatus;
                        oldAttempt.Status = mappedTerminalStatus;
                        if (inspection.OrderStatus is "TERMINATED" or "CANCELLED")
                            oldAttempt.TerminatedAtUtc ??= rotateNow;
                        oldAttempt.SupersededAtUtc = rotateNow;
                        oldAttempt.ReplacedByGatewayOrderId = orderId;
                        oldAttempt.Notes = restart
                            ? "Terminated and replaced via explicit admin payment restart."
                            : "Expired/terminated unpaid order replaced on resume.";
                        oldAttempt.UpdatedAtUtc = rotateNow;
                    }
                    else
                    {
                        _db.CmsSubscriptionPaymentAttempts.Add(new CmsSubscriptionPaymentAttempt
                        {
                            SubscriptionPurchaseId = rotating.Id,
                            HospitalId = rotating.HospitalId,
                            AdminUserId = rotating.AdminUserId,
                            AttemptNumber = Math.Max(1, rotating.PaymentAttemptCount),
                            GatewayMode = mode,
                            CashfreeCredentialId = rotating.CashfreeCredentialId!.Value,
                            GatewayOrderId = priorOrderId,
                            PaymentIdempotencyKey = rotating.PaymentIdempotencyKey!.Value,
                            CfOrderId = inspection.CfOrderId ?? rotating.CfOrderId,
                            PaymentSessionId = rotating.PaymentSessionId,
                            Amount = rotating.Amount,
                            Currency = "INR",
                            Status = mappedTerminalStatus,
                            GatewayOrderStatus = inspection.OrderStatus,
                            TerminatedAtUtc = inspection.OrderStatus is "TERMINATED" or "CANCELLED" ? rotateNow : null,
                            SupersededAtUtc = rotateNow,
                            ReplacedByGatewayOrderId = orderId,
                            Notes = restart
                                ? "Terminated and replaced via explicit admin payment restart."
                                : "Expired/terminated unpaid order replaced on resume.",
                            CreatedAtUtc = rotating.LastPaymentAttemptAt ?? rotating.CreatedAt,
                            UpdatedAtUtc = rotateNow
                        });
                    }

                    rotating.GatewayOrderId = orderId;
                    rotating.PaymentIdempotencyKey = idempotencyKey;
                    rotating.CashfreeCredentialId = credentialId;
                    rotating.CfOrderId = null;
                    rotating.PaymentSessionId = null;
                    rotating.PaymentStatus = "Pending";
                    rotating.PaymentFailureReason = null;
                    rotating.PaymentAttemptCount++;
                    rotating.LastPaymentAttemptAt = rotateNow;

                    _db.CmsSubscriptionPaymentAttempts.Add(new CmsSubscriptionPaymentAttempt
                    {
                        SubscriptionPurchaseId = rotating.Id,
                        HospitalId = rotating.HospitalId,
                        AdminUserId = rotating.AdminUserId,
                        AttemptNumber = rotating.PaymentAttemptCount,
                        GatewayMode = mode,
                        CashfreeCredentialId = credentialId,
                        GatewayOrderId = orderId,
                        PaymentIdempotencyKey = idempotencyKey,
                        Amount = rotating.Amount,
                        Currency = "INR",
                        Status = "Pending",
                        Notes = restart ? "Replacement order created on explicit restart." : "Replacement order created on resume.",
                        CreatedAtUtc = rotateNow,
                        UpdatedAtUtc = rotateNow
                    });

                    await _db.SaveChangesAsync();
                    await rotateTx.CommitAsync();
                    _db.Entry(rotating).State = EntityState.Detached;
                }
                catch (Exception ex) when (IsConcurrencyOrLockConflict(ex))
                {
                    try { await rotateTx.RollbackAsync(); } catch { }
                    _db.ChangeTracker.Clear();
                    return Conflict(new
                    {
                        message = "Concurrent payment session update detected; verify or retry.",
                        purchaseId,
                        orderId,
                        requiresReconciliation = true
                    });
                }

                try
                {
                    var replaced = await _gateway.CreateOrderWithCredentialAsync(mode, purchase.Amount,
                        orderId, $"cms-admin-{admin.Id}", purchase.MobileNumber,
                        idempotencyKey, credentialId);
                    cfId = replaced.CfOrderId;
                    session = replaced.PaymentSessionId;
                    gatewayOrderStatus = "ACTIVE";
                    gatewayTransactionStatus = "NONE";
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "CMS replacement order requires reconciliation. PurchaseId={PurchaseId}, OrderId={OrderId}", purchaseId, orderId);
                    return StatusCode(502, new { message = "Order outcome uncertain. Verify existing order before retrying.", purchaseId, orderId, requiresReconciliation = true });
                }
            }
            else
            {
                var canRestartNow = string.Equals(inspection.OrderStatus, "ACTIVE", StringComparison.OrdinalIgnoreCase) &&
                    !inspection.HasSuccessfulPayment &&
                    !inspection.HasPendingOrUncertainPayment &&
                    !inspection.IsTerminationPending;

                _logger.LogInformation(
                    "CMS subscription order cannot be reused directly; conflict returned. PurchaseId={PurchaseId}, OrderId={OrderId}, GatewayOrderStatus={GatewayOrderStatus}, TransactionStatuses={TransactionStatuses}, CanRestartNow={CanRestartNow}",
                    purchaseId, orderId, inspection.OrderStatus, txList, canRestartNow);

                return Conflict(new
                {
                    message = inspection.ConflictReason ?? "Order is not payable; verify or reconcile it.",
                    purchaseId,
                    orderId,
                    gatewayOrderStatus = inspection.OrderStatus,
                    gatewayTransactionStatus = inspection.GatewayTransactionStatus,
                    hasPendingTransaction = inspection.HasPendingOrUncertainPayment,
                    isTerminationPending = inspection.IsTerminationPending,
                    requiresReconciliation = !canRestartNow,
                    canResumePayment = false,
                    canRestartPayment = canRestartNow
                });
            }
        }
        else
        {
            try
            {
                var result = await _gateway.CreateOrderWithCredentialAsync(mode, purchase.Amount,
                    orderId, $"cms-admin-{admin.Id}", purchase.MobileNumber,
                    idempotencyKey, credentialId);
                cfId = result.CfOrderId;
                session = result.PaymentSessionId;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CMS order requires reconciliation. PurchaseId={PurchaseId}, OrderId={OrderId}", purchaseId, orderId);
                return StatusCode(502, new { message = "Order outcome uncertain. Verify existing order before retrying.", purchaseId, orderId, requiresReconciliation = true });
            }
        }

        _db.ChangeTracker.Clear();
        await using var saveTx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var current = (await _db.SubscriptionPurchases.FromSqlInterpolated(
                $"SELECT * FROM SubscriptionPurchases WHERE Id = {purchaseId} FOR UPDATE").ToListAsync()).Single();
            if (current.GatewayOrderId != orderId || current.CashfreeCredentialId != credentialId ||
                current.GatewayMode != mode || current.Amount != purchase.Amount ||
                current.AdminUserId != admin.Id || current.HospitalId != admin.HospitalId ||
                !current.CanRequestPaymentResume ||
                current.PaymentIdempotencyKey != idempotencyKey ||
                (current.CfOrderId != null && current.CfOrderId != cfId))
            {
                await saveTx.RollbackAsync();
                _db.ChangeTracker.Clear();
                return Conflict(new { message = "Purchase changed; verify payment status." });
            }

            var savedNow = DateTime.UtcNow;
            current.PaymentStatus = "Pending";
            current.PaymentFailureReason = null;
            current.CfOrderId = cfId;
            current.PaymentSessionId = session;

            var currentAttempt = (await _db.CmsSubscriptionPaymentAttempts
                .FromSqlInterpolated($"SELECT * FROM CmsSubscriptionPaymentAttempts WHERE GatewayOrderId = {orderId} FOR UPDATE")
                .ToListAsync())
                .SingleOrDefault();
            if (currentAttempt != null && currentAttempt.SubscriptionPurchaseId == current.Id)
            {
                currentAttempt.CfOrderId = cfId;
                currentAttempt.PaymentSessionId = session;
                currentAttempt.GatewayOrderStatus = "ACTIVE";
                currentAttempt.UpdatedAtUtc = savedNow;
            }
            else if (currentAttempt == null)
            {
                _db.CmsSubscriptionPaymentAttempts.Add(new CmsSubscriptionPaymentAttempt
                {
                    SubscriptionPurchaseId = current.Id,
                    HospitalId = current.HospitalId,
                    AdminUserId = current.AdminUserId,
                    AttemptNumber = Math.Max(1, current.PaymentAttemptCount),
                    GatewayMode = mode,
                    CashfreeCredentialId = credentialId,
                    GatewayOrderId = orderId,
                    PaymentIdempotencyKey = idempotencyKey,
                    CfOrderId = cfId,
                    PaymentSessionId = session,
                    Amount = current.Amount,
                    Currency = "INR",
                    Status = "Pending",
                    GatewayOrderStatus = "ACTIVE",
                    Notes = "Recorded Cashfree subscription payment attempt.",
                    CreatedAtUtc = current.LastPaymentAttemptAt ?? current.CreatedAt,
                    UpdatedAtUtc = savedNow
                });
            }

            if (mode == PaymentModePolicy.LiveMode)
                AuditLiveSubscriptionAction(admin, "Live CMS Subscription Order Created",
                    $"PurchaseId={purchaseId}; OrderId={orderId}; Amount={current.Amount:F2}; CredentialId={credentialId}; ReplacedPrior={(reused && !string.Equals(originalOrderId, orderId, StringComparison.Ordinal))}");
            await _db.SaveChangesAsync();
            await saveTx.CommitAsync();

            var reusedExistingOrder =
                reused &&
                string.Equals(
                    originalOrderId,
                    orderId,
                    StringComparison.Ordinal);

            return Ok(new
            {
                purchaseId,
                orderId,
                cfOrderId = cfId,
                paymentSessionId = session,
                amount = current.Amount,
                currency = "INR",
                merchant = "CMS Owner",
                mode,
                isSandbox = mode == "Test",
                paymentStatus = current.PaymentStatus,
                gatewayOrderStatus,
                gatewayTransactionStatus,
                requiresReconciliation = false,
                canResumePayment = true,
                canRestartPayment = true,
                paymentAttemptCount = current.PaymentAttemptCount,
                reusedExistingOrder,
                originalOrderReplaced = reused && !reusedExistingOrder
            });
        }
        catch (Exception ex) when (IsConcurrencyOrLockConflict(ex))
        {
            try { await saveTx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            return Conflict(new
            {
                message = "Concurrent payment session update detected; verify or retry.",
                purchaseId,
                orderId,
                requiresReconciliation = true
            });
        }
    }

    private static bool IsConcurrencyOrLockConflict(Exception ex)
    {
        for (var cur = ex; cur != null; cur = cur.InnerException)
        {
            if (cur is DbUpdateConcurrencyException or DbUpdateException)
                return true;

            if (cur is System.Data.Common.DbException)
            {
                var msg = cur.Message ?? string.Empty;
                if (msg.Contains("locked", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("busy", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("deadlock", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("serialization", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("unique constraint", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    private static string GatewayText(JsonElement value, string name)
    {
        var field = value.GetProperty(name);
        var text = field.ValueKind == JsonValueKind.Number ? field.GetRawText() : field.GetString();
        return !string.IsNullOrWhiteSpace(text) ? text : throw new InvalidOperationException("Missing gateway field.");
    }

    // =================================================
    // PAYMENTS - VERIFY CMS SUBSCRIPTION PAYMENT
    // =================================================

    [HttpPost("verify")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Verify(
        [FromBody] VerifyCmsCashfreePaymentDto dto)
    {
        if (dto == null || dto.PurchaseId <= 0)
            return BadRequest(new { message = "Purchase ID is required." });

        var userId = CurrentUserId();

        if (!userId.HasValue)
            return Unauthorized();

        var admin = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == userId.Value &&
                x.Role == "Admin" &&
                x.IsActive);

        if (admin == null)
            return Unauthorized();

        var purchase = await _db.SubscriptionPurchases
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == dto.PurchaseId);

        if (purchase == null)
            return NotFound();

        // =================================================
        // PAYMENTS - VERIFY ADMIN AND HOSPITAL OWNERSHIP
        // =================================================

        if (purchase.AdminUserId != admin.Id ||
            (!admin.HospitalId.HasValue || purchase.HospitalId != admin.HospitalId))
            return Forbid();

        if (!admin.EmailVerified) return StatusCode(403, new { message = "Verify your email before payment." });

        if (!IsFinancialEnvironmentAllowed(purchase.GatewayMode))
            return Conflict(new { message = "Payment mode does not match the financial database environment." });

        var requestedOrderId = string.IsNullOrWhiteSpace(dto.OrderId) ? null : dto.OrderId.Trim();

        var recordedAttempts = await _db.CmsSubscriptionPaymentAttempts.AsNoTracking()
            .Where(x => x.SubscriptionPurchaseId == purchase.Id)
            .OrderByDescending(x => x.AttemptNumber)
            .ToListAsync();

        var candidates = new List<(string OrderId, string Mode, int CredentialId, string? CfOrderId)>();
        if (!string.IsNullOrWhiteSpace(purchase.GatewayOrderId) &&
            PaymentModePolicy.IsValidMode(purchase.GatewayMode) &&
            purchase.CashfreeCredentialId is > 0 &&
            (requestedOrderId == null || string.Equals(purchase.GatewayOrderId, requestedOrderId, StringComparison.Ordinal)))
        {
            candidates.Add((purchase.GatewayOrderId, purchase.GatewayMode!, purchase.CashfreeCredentialId.Value, purchase.CfOrderId));
        }

        foreach (var attempt in recordedAttempts)
        {
            if (requestedOrderId != null && !string.Equals(attempt.GatewayOrderId, requestedOrderId, StringComparison.Ordinal))
                continue;
            if (candidates.Any(c => string.Equals(c.OrderId, attempt.GatewayOrderId, StringComparison.Ordinal)))
                continue;
            if (PaymentModePolicy.IsValidMode(attempt.GatewayMode) && attempt.CashfreeCredentialId > 0 &&
                IsFinancialEnvironmentAllowed(attempt.GatewayMode))
            {
                candidates.Add((attempt.GatewayOrderId, attempt.GatewayMode, attempt.CashfreeCredentialId, attempt.CfOrderId));
            }
        }

        if (candidates.Count == 0)
            return Conflict(new { message = requestedOrderId != null ? "Requested Cashfree order was not found for this purchase." : "Original Cashfree order identity missing." });

        string? matchedOrderId = null;
        string? matchedMode = null;
        int matchedCredentialId = 0;
        string? matchedPaymentId = null;
        string? matchedCfOrderId = null;
        Exception? lastPrimaryGatewayException = null;

        foreach (var candidate in candidates)
        {
            try
            {
                var payment = await _gateway.FindSuccessfulPaymentAsync(
                    candidate.Mode, candidate.OrderId, purchase.Amount, candidate.CredentialId);
                if (payment == null)
                    continue;

                var remote = await _gateway.FetchOrderAsync(candidate.Mode, candidate.OrderId, candidate.CredentialId);
                if (GatewayText(remote, "order_id") != candidate.OrderId ||
                    remote.GetProperty("order_amount").GetDecimal() != purchase.Amount ||
                    GatewayText(remote, "order_currency") != "INR")
                {
                    if (candidates.Count == 1)
                        return Conflict(new { message = "Gateway order identity, amount or currency mismatch." });
                    continue;
                }

                var cfId = GatewayText(remote, "cf_order_id");
                if (candidate.CfOrderId != null && candidate.CfOrderId != cfId)
                {
                    if (candidates.Count == 1)
                        return Conflict(new { message = "Gateway provider order identity mismatch." });
                    continue;
                }

                matchedOrderId = candidate.OrderId;
                matchedMode = candidate.Mode;
                matchedCredentialId = candidate.CredentialId;
                matchedPaymentId = payment.PaymentId;
                matchedCfOrderId = cfId;
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CMS payment verification lookup failed. PurchaseId={PurchaseId}, OrderId={OrderId}", purchase.Id, candidate.OrderId);
                lastPrimaryGatewayException ??= ex;
            }
        }

        if (matchedPaymentId == null || matchedOrderId == null || matchedMode == null || matchedCfOrderId == null)
        {
            if (lastPrimaryGatewayException != null)
                return StatusCode(502, new { message = "Unable to verify payment.", purchaseId = purchase.Id, requiresReconciliation = true });

            var primary = candidates[0];
            try
            {
                var latestInspection = await _gateway.InspectOrderForResumeOrRestartAsync(
                    primary.Mode, primary.OrderId, purchase.Amount, primary.CredentialId, restartRequested: false);
                var txSummary = latestInspection.TransactionStatuses is { Count: > 0 }
                    ? string.Join(",", latestInspection.TransactionStatuses)
                    : "NONE";
                var hasPendingOrTermination = latestInspection.HasPendingOrUncertainPayment || latestInspection.IsTerminationPending;
                var canRetryNow = !latestInspection.HasSuccessfulPayment && !hasPendingOrTermination &&
                    (latestInspection.CanReuseActive || latestInspection.CanReplaceTerminalUnpaid);
                var canRestartNow = !latestInspection.HasSuccessfulPayment && !hasPendingOrTermination;

                _logger.LogInformation(
                    "CMS payment verify completed without capture. PurchaseId={PurchaseId}, OrderId={OrderId}, LocalPaymentStatus={LocalPaymentStatus}, GatewayOrderStatus={GatewayOrderStatus}, TransactionStatuses={TransactionStatuses}, CanRetry={CanRetry}, CanRestart={CanRestart}",
                    purchase.Id, primary.OrderId, purchase.PaymentStatus, latestInspection.OrderStatus, txSummary, canRetryNow, canRestartNow);

                return Conflict(new
                {
                    message = latestInspection.ConflictReason ??
                        (hasPendingOrTermination
                            ? "Payment attempt is still being verified by Cashfree. Check payment status before retrying."
                            : "No completed payment found at Cashfree. You may safely Resume Payment or Restart Payment Session."),
                    purchaseId = purchase.Id,
                    orderId = primary.OrderId,
                    paymentStatus = purchase.PaymentStatus,
                    gatewayOrderStatus = latestInspection.OrderStatus,
                    gatewayTransactionStatus = latestInspection.GatewayTransactionStatus,
                    hasPendingTransaction = latestInspection.HasPendingOrUncertainPayment,
                    isTerminationPending = latestInspection.IsTerminationPending,
                    requiresReconciliation = hasPendingOrTermination || !canRetryNow,
                    canResumePayment = canRetryNow,
                    canRestartPayment = canRestartNow
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "CMS payment verification follow-up inspection failed. PurchaseId={PurchaseId}, OrderId={OrderId}", purchase.Id, primary.OrderId);
                return Conflict(new
                {
                    message = "No successful matching payment found.",
                    purchaseId = purchase.Id,
                    orderId = primary.OrderId,
                    requiresReconciliation = true
                });
            }
        }

        return await VerifyAndRecordCapturedPaymentCoreAsync(
            admin,
            purchase.Id,
            matchedOrderId,
            matchedPaymentId,
            matchedCfOrderId,
            matchedMode,
            matchedCredentialId,
            purchase.Amount);
    }

    private async Task<IActionResult> VerifyAndRecordCapturedPaymentCoreAsync(
        User admin,
        int purchaseId,
        string orderId,
        string paymentId,
        string cfOrderId,
        string mode,
        int credentialId,
        decimal expectedAmount)
    {
        _db.ChangeTracker.Clear();
        await using var tx = await _db.Database
            .BeginTransactionAsync(IsolationLevel.Serializable);

        var locked = (await _db.SubscriptionPurchases
            .FromSqlInterpolated(
                $"SELECT * FROM SubscriptionPurchases WHERE Id = {purchaseId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault();

        if (locked == null)
        {
            await tx.RollbackAsync();
            return NotFound();
        }

        var lockedAttempts = await _db.CmsSubscriptionPaymentAttempts
            .FromSqlInterpolated(
                $"SELECT * FROM CmsSubscriptionPaymentAttempts WHERE SubscriptionPurchaseId = {purchaseId} FOR UPDATE")
            .ToListAsync();

        var matchedAttempt = lockedAttempts.SingleOrDefault(x =>
            string.Equals(x.GatewayOrderId, orderId, StringComparison.Ordinal));
        var isCurrentOrder = string.Equals(locked.GatewayOrderId, orderId, StringComparison.Ordinal);

        if (locked.AdminUserId != admin.Id ||
            (!admin.HospitalId.HasValue || locked.HospitalId != admin.HospitalId) ||
            locked.Amount != expectedAmount ||
            !IsFinancialEnvironmentAllowed(mode) ||
            (!isCurrentOrder && matchedAttempt == null))
        {
            await tx.RollbackAsync();
            return Conflict(new { message = "Purchase ownership or payment details changed." });
        }

        if (isCurrentOrder &&
            (locked.GatewayMode != mode || locked.CashfreeCredentialId != credentialId ||
             (locked.CfOrderId != null && locked.CfOrderId != cfOrderId)))
        {
            await tx.RollbackAsync();
            return Conflict(new { message = "Purchase ownership or payment details changed." });
        }

        if (matchedAttempt != null &&
            (matchedAttempt.GatewayMode != mode || matchedAttempt.CashfreeCredentialId != credentialId ||
             matchedAttempt.Amount != expectedAmount ||
             (matchedAttempt.CfOrderId != null && matchedAttempt.CfOrderId != cfOrderId)))
        {
            await tx.RollbackAsync();
            return Conflict(new { message = "Order attempt credential or identity mismatch." });
        }

        // Prevent a Cashfree payment ID from being credited to multiple purchases.
        if (await _db.SubscriptionPurchases.AsNoTracking().AnyAsync(x =>
                x.Id != locked.Id && x.GatewayPaymentId == paymentId) ||
            await _db.CmsSubscriptionPaymentAttempts.AsNoTracking().AnyAsync(x =>
                x.SubscriptionPurchaseId != locked.Id && x.GatewayPaymentId == paymentId))
            return Conflict(new { message = "Payment identity is already associated with another purchase." });

        var isInitial = locked.PurchaseType == "Initial";

        // Idempotent success for the exact already-verified payment.
        if (locked.IsGatewayPaymentVerified &&
            locked.PaymentStatus == "Paid" &&
            locked.GatewayPaymentId == paymentId &&
            locked.GatewayOrderId == orderId)
        {
            var nowIdemp = DateTime.UtcNow;
            if (matchedAttempt != null && (!matchedAttempt.IsGatewayPaymentVerified || matchedAttempt.GatewayPaymentId != paymentId))
            {
                matchedAttempt.CfOrderId = cfOrderId;
                matchedAttempt.GatewayOrderStatus = "PAID";
                matchedAttempt.GatewayPaymentId = paymentId;
                matchedAttempt.IsGatewayPaymentVerified = true;
                matchedAttempt.GatewayVerifiedAtUtc ??= locked.GatewayVerifiedAt ?? nowIdemp;
                matchedAttempt.PaidAtUtc ??= locked.PaidAt ?? nowIdemp;
                matchedAttempt.Status = "Paid";
                matchedAttempt.UpdatedAtUtc = nowIdemp;
                await _db.SaveChangesAsync();
            }

            if (isInitial && !locked.ActivatedAt.HasValue)
            {
                var recovered = await ActivateInitialSubscriptionAsync(
                    locked, admin.HospitalId!.Value, admin.Id);
                if (recovered == null)
                    return Conflict(new { message = "Verified payment exists, but clinic subscription activation requires review." });
                await _db.SaveChangesAsync();
            }
            await tx.CommitAsync();
            await PublishSubscriptionPaymentAsync(locked.Id);

            return Ok(new
            {
                purchaseId = locked.Id,
                orderId = locked.GatewayOrderId,
                paymentStatus = locked.PaymentStatus,
                gatewayPaymentId = locked.GatewayPaymentId,
                isGatewayPaymentVerified = true,
                gatewayVerifiedAt = locked.GatewayVerifiedAt,
                subscriptionActivated = locked.ActivatedAt.HasValue,
                gatewayMode = mode,
                isSandbox = mode == "Test",
                paymentConfirmed = true,
                realPaymentConfirmed = mode == "Live",
                alreadyProcessed = true
            });
        }

        // Duplicate payment detected on a superseded order after another payment already paid/activated the purchase!
        if ((!string.IsNullOrWhiteSpace(locked.GatewayPaymentId) && locked.GatewayPaymentId != paymentId) ||
            locked.ActivatedAt.HasValue ||
            locked.IsGatewayPaymentVerified ||
            locked.PaymentStatus == "Paid")
        {
            var dupNow = DateTime.UtcNow;
            if (matchedAttempt != null && string.IsNullOrWhiteSpace(matchedAttempt.GatewayPaymentId))
            {
                matchedAttempt.CfOrderId ??= cfOrderId;
                matchedAttempt.GatewayOrderStatus = "PAID";
                matchedAttempt.GatewayPaymentId = paymentId;
                matchedAttempt.IsGatewayPaymentVerified = true;
                matchedAttempt.GatewayVerifiedAtUtc ??= dupNow;
                matchedAttempt.PaidAtUtc ??= dupNow;
                matchedAttempt.Status = "DuplicateReviewRequired";
                matchedAttempt.Notes = $"Duplicate payment {paymentId} found on order {orderId}; purchase already settled via {locked.GatewayPaymentId ?? locked.GatewayOrderId}.";
                matchedAttempt.UpdatedAtUtc = dupNow;
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            else
            {
                await tx.RollbackAsync();
            }

            return Conflict(new
            {
                message = "A different payment is already recorded for this purchase. Manual refund review required.",
                purchaseId = locked.Id,
                orderId,
                gatewayPaymentId = paymentId,
                existingGatewayPaymentId = locked.GatewayPaymentId,
                requiresReconciliation = true
            });
        }

        if (locked.PaymentStatus is not ("Pending" or "Failed") ||
            (isInitial && locked.AdminCreationStatus != "Created"))
        {
            await tx.RollbackAsync();
            return Conflict(new { message = "Purchase state requires reconciliation." });
        }

        var verifiedAt = DateTime.UtcNow;

        if (matchedAttempt != null)
        {
            matchedAttempt.CfOrderId = cfOrderId;
            matchedAttempt.GatewayOrderStatus = "PAID";
            matchedAttempt.GatewayPaymentId = paymentId;
            matchedAttempt.IsGatewayPaymentVerified = true;
            matchedAttempt.GatewayVerifiedAtUtc ??= verifiedAt;
            matchedAttempt.PaidAtUtc ??= verifiedAt;
            matchedAttempt.Status = "Paid";
            if (!isCurrentOrder)
                matchedAttempt.Notes = $"Paid via earlier order {orderId} before completion on replacement order {locked.GatewayOrderId}.";
            matchedAttempt.UpdatedAtUtc = verifiedAt;
        }
        else
        {
            _db.CmsSubscriptionPaymentAttempts.Add(new CmsSubscriptionPaymentAttempt
            {
                SubscriptionPurchaseId = locked.Id,
                HospitalId = locked.HospitalId,
                AdminUserId = locked.AdminUserId,
                AttemptNumber = Math.Max(1, locked.PaymentAttemptCount),
                GatewayMode = mode,
                CashfreeCredentialId = credentialId,
                GatewayOrderId = orderId,
                PaymentIdempotencyKey = locked.PaymentIdempotencyKey ?? Guid.NewGuid(),
                CfOrderId = cfOrderId,
                PaymentSessionId = locked.PaymentSessionId,
                Amount = locked.Amount,
                Currency = "INR",
                Status = "Paid",
                GatewayOrderStatus = "PAID",
                GatewayPaymentId = paymentId,
                IsGatewayPaymentVerified = true,
                GatewayVerifiedAtUtc = verifiedAt,
                PaidAtUtc = verifiedAt,
                Notes = "Recorded during payment verification.",
                CreatedAtUtc = locked.LastPaymentAttemptAt ?? locked.CreatedAt,
                UpdatedAtUtc = verifiedAt
            });
        }

        if (!isCurrentOrder && matchedAttempt != null)
        {
            foreach (var other in lockedAttempts.Where(x => x.Id != matchedAttempt.Id && x.Status is "Pending" or "Active"))
            {
                other.Status = "Superseded";
                other.SupersededAtUtc ??= verifiedAt;
                other.Notes = $"Superseded because purchase was paid via order {orderId}.";
                other.UpdatedAtUtc = verifiedAt;
            }

            // Pin purchase to the actually paid order & credential, never attaching the old payment to a replacement order.
            locked.GatewayOrderId = matchedAttempt.GatewayOrderId;
            locked.CashfreeCredentialId = matchedAttempt.CashfreeCredentialId;
            locked.PaymentIdempotencyKey = matchedAttempt.PaymentIdempotencyKey;
            locked.PaymentSessionId = matchedAttempt.PaymentSessionId;
            locked.GatewayMode = matchedAttempt.GatewayMode;
        }

        locked.CfOrderId = cfOrderId;
        locked.GatewayPaymentId = paymentId;
        locked.TransactionReference = paymentId;
        locked.IsGatewayPaymentVerified = true;
        locked.GatewayVerifiedAt = verifiedAt;
        locked.PaymentStatus = "Paid";
        locked.PaidAt ??= verifiedAt;
        locked.PaymentFailureReason = null;

        if (isInitial)
        {
            var activated = await ActivateInitialSubscriptionAsync(
                locked, admin.HospitalId!.Value, admin.Id);
            if (activated == null)
            {
                if (mode == PaymentModePolicy.LiveMode)
                    AuditLiveSubscriptionAction(admin, "Live CMS Subscription Payment Verified",
                        $"PurchaseId={locked.Id}; OrderId={orderId}; PaymentId={paymentId}; Amount={locked.Amount:F2}; Activated=false");
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
                await PublishSubscriptionPaymentAsync(locked.Id);
                return Conflict(new
                {
                    message = "Captured payment recorded; initial subscription activation requires review.",
                    purchaseId = locked.Id,
                    orderId = locked.GatewayOrderId,
                    paymentStatus = locked.PaymentStatus,
                    isGatewayPaymentVerified = true,
                    subscriptionActivated = false,
                    requiresReconciliation = true
                });
            }
        }

        if (mode == PaymentModePolicy.LiveMode)
            AuditLiveSubscriptionAction(admin, "Live CMS Subscription Payment Verified",
                $"PurchaseId={locked.Id}; OrderId={orderId}; PaymentId={paymentId}; Amount={locked.Amount:F2}; Activated={locked.ActivatedAt.HasValue}");

        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await PublishSubscriptionPaymentAsync(locked.Id);

        return Ok(new
        {
            purchaseId = locked.Id,
            orderId = locked.GatewayOrderId,
            reconciledOlderOrder = !isCurrentOrder,
            paymentStatus = locked.PaymentStatus,
            gatewayPaymentId = locked.GatewayPaymentId,
            gatewayMode = locked.GatewayMode,
            isSandbox = mode == "Test",
            paymentConfirmed = true,
            realPaymentConfirmed = mode == "Live",
            isGatewayPaymentVerified = locked.IsGatewayPaymentVerified,
            gatewayVerifiedAt = locked.GatewayVerifiedAt,
            paidAt = locked.PaidAt,
            subscriptionActivated = locked.ActivatedAt.HasValue,
            subscriptionId = isInitial ? await _db.ClinicSubscriptions.AsNoTracking()
                .Where(x => x.HospitalId == locked.HospitalId && x.CreatedByUserId == admin.Id)
                .OrderByDescending(x => x.CreatedAt).Select(x => (int?)x.Id).FirstOrDefaultAsync() : null,
            message = mode == "Test" ? "Sandbox payment verified and recorded in the isolated test database. No real money transferred." : isInitial
                ? "Captured Initial subscription payment verified. Clinic subscription activated successfully."
                : "Captured Cashfree payment verified and recorded."
        });
    }

    // =================================================
    // PAYMENTS - GET / RECONCILE SUBSCRIPTION PAYMENT STATUS
    // =================================================

    [HttpGet("{purchaseId:int}/status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetStatus(int purchaseId, [FromQuery] bool refresh = false)
        => await GetOrReconcileStatusCoreAsync(purchaseId, queryGateway: refresh);

    [HttpPost("{purchaseId:int}/reconcile")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> ReconcilePaymentStatus(int purchaseId)
        => await GetOrReconcileStatusCoreAsync(purchaseId, queryGateway: true);

    private async Task<IActionResult> GetOrReconcileStatusCoreAsync(int purchaseId, bool queryGateway)
    {
        var userId = CurrentUserId();

        if (!userId.HasValue)
            return Unauthorized();

        var admin = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == userId.Value &&
                x.Role == "Admin" &&
                x.IsActive);

        if (admin == null)
            return Unauthorized();

        var purchase = await _db.SubscriptionPurchases
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == purchaseId && x.AdminUserId == admin.Id &&
                x.HospitalId == admin.HospitalId && admin.HospitalId != null);

        if (purchase == null)
            return NotFound();

        var baseCanResume = purchase.CanRequestPaymentResume &&
            !purchase.RazorpayCredentialId.HasValue &&
            (string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
             (purchase.HasPinnedCashfreeOrder && IsFinancialEnvironmentAllowed(purchase.GatewayMode)));

        var attempts = await _db.CmsSubscriptionPaymentAttempts.AsNoTracking()
            .Where(x => x.SubscriptionPurchaseId == purchase.Id)
            .OrderByDescending(x => x.AttemptNumber)
            .Select(x => new
            {
                x.AttemptNumber,
                x.GatewayOrderId,
                x.Status,
                x.GatewayOrderStatus,
                x.IsGatewayPaymentVerified,
                x.ReplacedByGatewayOrderId,
                x.CreatedAtUtc,
                x.SupersededAtUtc,
                x.TerminatedAtUtc
            })
            .ToListAsync();

        var localPaid = purchase.IsGatewayPaymentVerified &&
            purchase.PaymentStatus == "Paid" &&
            IsFinancialEnvironmentAllowed(purchase.GatewayMode);

        string? gatewayOrderStatus = localPaid ? "PAID" : null;
        string? gatewayTransactionStatus = localPaid ? "SUCCESS" : null;
        var hasPendingTransaction = false;
        var isTerminationPending = false;
        var requiresReconciliation = false;
        var canResumePayment = baseCanResume && !localPaid;
        var canRestartPayment = baseCanResume && !localPaid && !string.IsNullOrWhiteSpace(purchase.GatewayOrderId);
        var reusableOrderAvailable = false;
        string? reconciledMessage = null;
        var statusSource = "LocalDatabase";

        if (queryGateway && !localPaid && !purchase.RazorpayCredentialId.HasValue)
        {
            var candidates = new List<(string OrderId, string Mode, int CredentialId, string? CfOrderId)>();
            if (!string.IsNullOrWhiteSpace(purchase.GatewayOrderId) &&
                PaymentModePolicy.IsValidMode(purchase.GatewayMode) &&
                purchase.CashfreeCredentialId is > 0 &&
                IsFinancialEnvironmentAllowed(purchase.GatewayMode))
            {
                candidates.Add((purchase.GatewayOrderId, purchase.GatewayMode!, purchase.CashfreeCredentialId.Value, purchase.CfOrderId));
            }

            var recorded = await _db.CmsSubscriptionPaymentAttempts.AsNoTracking()
                .Where(x => x.SubscriptionPurchaseId == purchase.Id)
                .OrderByDescending(x => x.AttemptNumber)
                .ToListAsync();
            foreach (var item in recorded)
            {
                if (candidates.Any(c => string.Equals(c.OrderId, item.GatewayOrderId, StringComparison.Ordinal)))
                    continue;
                if (PaymentModePolicy.IsValidMode(item.GatewayMode) && item.CashfreeCredentialId > 0 &&
                    IsFinancialEnvironmentAllowed(item.GatewayMode))
                {
                    candidates.Add((item.GatewayOrderId, item.GatewayMode, item.CashfreeCredentialId, item.CfOrderId));
                }
            }

            if (candidates.Count > 0)
            {
                CmsSubscriptionCashfreeService.OrderInspectionResult? primaryInspection = null;
                CmsSubscriptionCashfreeService.OrderInspectionResult? paidInspection = null;
                int paidCredId = 0;
                string? paidMode = null;

                foreach (var candidate in candidates)
                {
                    try
                    {
                        var inspected = await _gateway.InspectOrderForResumeOrRestartAsync(
                            candidate.Mode, candidate.OrderId, purchase.Amount, candidate.CredentialId, restartRequested: false);
                        primaryInspection ??= inspected;
                        if (inspected.HasSuccessfulPayment &&
                            !string.IsNullOrWhiteSpace(inspected.SuccessfulPaymentId) &&
                            !string.IsNullOrWhiteSpace(inspected.CfOrderId))
                        {
                            paidInspection = inspected;
                            paidCredId = candidate.CredentialId;
                            paidMode = candidate.Mode;
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Cashfree live status reconciliation lookup failed. PurchaseId={PurchaseId}, OrderId={OrderId}", purchase.Id, candidate.OrderId);
                        if (primaryInspection == null && candidate.OrderId == candidates[0].OrderId)
                        {
                            return StatusCode(502, new
                            {
                                message = "Unable to reach Cashfree to check payment status. Try checking status again shortly.",
                                purchaseId = purchase.Id,
                                orderId = candidate.OrderId,
                                requiresReconciliation = true,
                                canResumePayment = false,
                                canRestartPayment = false
                            });
                        }
                    }
                }

                if (paidInspection != null && paidMode != null)
                {
                    var verified = await VerifyAndRecordCapturedPaymentCoreAsync(
                        admin,
                        purchase.Id,
                        paidInspection.OrderId,
                        paidInspection.SuccessfulPaymentId!,
                        paidInspection.CfOrderId!,
                        paidMode,
                        paidCredId,
                        purchase.Amount);

                    if (verified is OkObjectResult okVerified)
                        return okVerified;
                    return verified;
                }

                if (primaryInspection != null)
                {
                    statusSource = "CashfreeGateway";
                    gatewayOrderStatus = primaryInspection.OrderStatus;
                    gatewayTransactionStatus = primaryInspection.GatewayTransactionStatus;
                    hasPendingTransaction = primaryInspection.HasPendingOrUncertainPayment;
                    isTerminationPending = primaryInspection.IsTerminationPending;

                    if (hasPendingTransaction || isTerminationPending)
                    {
                        requiresReconciliation = true;
                        canResumePayment = false;
                        canRestartPayment = false;
                        reconciledMessage = primaryInspection.ConflictReason ??
                            "Previous payment is still being verified with Cashfree. Click Check Payment Status again shortly.";
                    }
                    else if (primaryInspection.CanReuseActive || primaryInspection.CanReplaceTerminalUnpaid)
                    {
                        requiresReconciliation = false;
                        reusableOrderAvailable = primaryInspection.CanReuseActive;
                        canResumePayment = baseCanResume;
                        canRestartPayment = baseCanResume;
                        reconciledMessage = primaryInspection.CanReuseActive
                            ? "No pending payment at Cashfree. You can safely Resume Payment or Restart Payment Session."
                            : "Previous Cashfree order expired or terminated without payment. You can safely create a new payment session.";
                    }
                    else
                    {
                        canResumePayment = false;
                        canRestartPayment = string.Equals(primaryInspection.OrderStatus, "ACTIVE", StringComparison.OrdinalIgnoreCase);
                        requiresReconciliation = !canRestartPayment;
                        reconciledMessage = primaryInspection.ConflictReason ??
                            "Previous session cannot be reused directly; restart the payment session or check status again.";
                    }

                    _logger.LogInformation(
                        "CMS payment reconciliation status evaluated. PurchaseId={PurchaseId}, OrderId={OrderId}, LocalPaymentStatus={LocalPaymentStatus}, GatewayOrderStatus={GatewayOrderStatus}, GatewayTransactionStatus={GatewayTransactionStatus}, RequiresReconciliation={RequiresReconciliation}, CanResume={CanResume}, CanRestart={CanRestart}",
                        purchase.Id, primaryInspection.OrderId, purchase.PaymentStatus, gatewayOrderStatus, gatewayTransactionStatus, requiresReconciliation, canResumePayment, canRestartPayment);
                }
            }
        }

        return Ok(new
        {
            purchase.Id,
            purchase.PurchaseType,
            purchase.Amount,
            purchase.PaymentStatus,
            purchase.GatewayOrderId,
            purchase.GatewayPaymentId,
            purchase.GatewayMode,
            isSandbox = purchase.GatewayMode == "Test",
            paymentConfirmed = localPaid,
            realPaymentConfirmed = purchase.GatewayMode == "Live" && localPaid,
            purchase.IsGatewayPaymentVerified,
            purchase.GatewayVerifiedAt,
            purchase.PaidAt,
            purchase.ActivatedAt,
            subscriptionActivated = purchase.ActivatedAt.HasValue,
            purchaseId = purchase.Id,
            lifecycleStatus = purchase.PurchaseLifecycleStatus,
            pendingPurchaseType = purchase.PendingPurchaseType,
            requiresCheckoutResolution = purchase.RequiresCheckoutResolution,
            canRequestPaymentResume = canResumePayment,
            canResumePayment,
            canRestartPayment,
            reusableOrderAvailable,
            hasPendingTransaction,
            isTerminationPending,
            requiresReconciliation,
            gatewayOrderStatus,
            gatewayTransactionStatus,
            paymentAttemptCount = purchase.PaymentAttemptCount,
            attempts,
            canCheckGatewayStatus = purchase.HasPinnedCashfreeOrder && IsFinancialEnvironmentAllowed(purchase.GatewayMode),
            requiresActivation = purchase.HasVerifiedCashfreePayment && !purchase.ActivatedAt.HasValue,
            message = reconciledMessage,
            statusSource
        });
    }
    // =================================================
    // PAYMENTS - CMS SUBSCRIPTION REFUND
    // =================================================
    public sealed class CmsRefundRequestDto
    {
        public decimal Amount { get; set; }
        public string? Reason { get; set; }
        public string? IdempotencyKey { get; set; }
    }

    [HttpPost("refunds/{purchaseId:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> RefundPurchase(
        int purchaseId,
        [FromBody] CmsRefundRequestDto dto)
    {
        if (purchaseId <= 0)
            return BadRequest(new { message = "Invalid subscription purchase ID." });

        if (dto == null)
            return BadRequest(new { message = "Refund details are required." });

        if (dto.Amount <= 0m ||
            decimal.Round(dto.Amount, 2) != dto.Amount)
        {
            return BadRequest(new { message = "Refund amount must be positive and have at most two decimal places." });
        }

        if (dto.Reason != null && dto.Reason.Length > 300)
            return BadRequest(new { message = "Refund reason cannot exceed 300 characters." });

        if (dto.IdempotencyKey != null &&
            (string.IsNullOrWhiteSpace(dto.IdempotencyKey) ||
             dto.IdempotencyKey.Length > 100 || dto.IdempotencyKey != dto.IdempotencyKey.Trim()))
        {
            return BadRequest(new { message = "Idempotency key must be 1 to 100 characters." });
        }

        // Clients should reuse this key when retrying the same request.
        // A stable key is mandatory; never generate a different key on retry.
        if (string.IsNullOrWhiteSpace(dto.IdempotencyKey))
            return BadRequest(new { message = "A stable idempotency key is required." });
        var requestKey = dto.IdempotencyKey;
        CmsSubscriptionRefund refund;
        string paymentId;
        string mode;
        int? credentialId;
        string orderId;

        // Lock the purchase while calculating and reserving the refundable
        // balance. Never make an external gateway call inside this transaction.
        await using (var tx = await _db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable))
        {
            var purchase = (await _db.SubscriptionPurchases
                .FromSqlInterpolated(
                    $"SELECT * FROM SubscriptionPurchases WHERE Id = {purchaseId} FOR UPDATE")
                .ToListAsync())
                .SingleOrDefault();

            if (purchase == null)
            {
                await tx.RollbackAsync();
                return NotFound(new { message = "Subscription purchase not found." });
            }

            // Check an existing request before evaluating the remaining balance.
            // Repeated requests must never trigger another gateway refund.
            var existing = await _db.CmsSubscriptionRefunds
                .AsNoTracking()
                .SingleOrDefaultAsync(x =>
                    x.SubscriptionPurchaseId == purchaseId &&
                    x.IdempotencyKey == requestKey);

            if (existing != null)
            {
                await tx.CommitAsync();

                if (existing.Amount != dto.Amount ||
                    !string.Equals(existing.Reason, dto.Reason, StringComparison.Ordinal))
                {
                    return Conflict(new
                    {
                        message = "This idempotency key was already used for different refund details.",
                        existingRefundId = existing.Id
                    });
                }

                // A requested refund may have reached Cashfree already.
                // Do not retry it automatically, even if the gateway ID
                // is still a local REQUESTED-* placeholder.
                return Ok(new
                {
                    existing.Id,
                    existing.GatewayRefundId,
                    existing.GatewayPaymentId,
                    existing.Amount,
                    existing.Status,
                    purchaseId,
                    idempotencyKey = requestKey,
                    mode = existing.Mode,
                    isSandbox = existing.Mode == "Test",
                    alreadyRequested = true,
                    requiresReconciliation = existing.Status is not ("processed" or "failed")
                });
            }

            if (!purchase.IsGatewayPaymentVerified ||
                purchase.PaymentStatus != "Paid" ||
                string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
                !IsFinancialEnvironmentAllowed(purchase.GatewayMode) || purchase.CashfreeCredentialId is null or <= 0 ||
                string.IsNullOrWhiteSpace(purchase.GatewayOrderId))
            {
                await tx.RollbackAsync();
                return Conflict(new
                {
                    message = "Only independently verified Cashfree purchases can be refunded."
                });
            }

            // A dispute can reserve or debit the same captured payment as a refund.
            // Until CMS dispute outcomes and settlement adjustments are independently
            // verified, conservatively block NEW refunds for any recorded dispute.
            // Include legacy records and identity conflicts; do not infer that a
            // closed/won/lost status releases the balance. Existing idempotent
            // requests above remain retrievable and reconciliation remains available.
            var hasDispute = await _db.CmsSubscriptionDisputes.AsNoTracking()
                .AnyAsync(x => x.SubscriptionPurchaseId == purchase.Id ||
                    x.GatewayPaymentId == purchase.GatewayPaymentId);
            if (hasDispute)
            {
                await tx.RollbackAsync();
                return Conflict(new
                {
                    status = "ReviewRequired",
                    message = "A recorded dispute requires financial review before a new refund can be issued.",
                    purchaseId,
                    requiresManualReview = true
                });
            }

            var reserved = await _db.CmsSubscriptionRefunds
                .Where(x => x.SubscriptionPurchaseId == purchaseId &&
                            x.Status != "failed")
                .SumAsync(x => (decimal?)x.Amount) ?? 0m;

            var refundable = purchase.Amount - reserved;
            if (reserved < 0m || refundable < 0m || dto.Amount > refundable)
            {
                await tx.RollbackAsync();
                return BadRequest(new
                {
                    message = "Refund amount exceeds the refundable purchase balance.",
                    refundableAmount = refundable
                });
            }

            paymentId = purchase.GatewayPaymentId;
            mode = purchase.GatewayMode;
            credentialId = purchase.CashfreeCredentialId;
            orderId = purchase.GatewayOrderId!;

            refund = new CmsSubscriptionRefund
            {
                SubscriptionPurchaseId = purchase.Id,
                HospitalId = purchase.HospitalId,
                GatewayPaymentId = paymentId,
                IdempotencyKey = requestKey,
                GatewayRefundId = "cms-r-" + Guid.NewGuid().ToString("N"),
                Amount = dto.Amount,
                Mode = mode,
                Status = "requested",
                Reason = dto.Reason
            };

            _db.CmsSubscriptionRefunds.Add(refund);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
        }

        try
        {
            // Always use the original payment's merchant mode and credential.
            var remote = await _gateway.RefundAsync(mode, orderId, paymentId,
                refund.GatewayRefundId, dto.Amount, dto.Reason, credentialId!.Value,
                new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(refund.GatewayRefundId)).AsSpan(0, 16)));
            var confirmed = await _gateway.FetchRefundAsync(mode, orderId, refund.GatewayRefundId, credentialId.Value);
            if (GatewayText(confirmed, "refund_id") != refund.GatewayRefundId ||
                GatewayText(confirmed, "cf_payment_id") != paymentId ||
                GatewayText(confirmed, "refund_currency") != "INR" ||
                confirmed.GetProperty("refund_amount").GetDecimal() != refund.Amount)
                throw new InvalidOperationException("Refund verification mismatch.");
            var result = (RefundId: GatewayText(confirmed, "refund_id"),
                Status: NormalizeRefundStatus(GatewayText(confirmed, "refund_status")));

            // The webhook may have updated this refund while the gateway call
            // was in progress. Reload and lock the row before saving the result.
            // Never regress a terminal webhook outcome to an earlier status.
            _db.Entry(refund).State = EntityState.Detached;
            await using var resultTx = await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable);

            var storedRefund = (await _db.CmsSubscriptionRefunds
                .FromSqlInterpolated(
                    $"SELECT * FROM CmsSubscriptionRefunds WHERE Id = {refund.Id} FOR UPDATE")
                .ToListAsync())
                .Single();

            if (storedRefund.SubscriptionPurchaseId != purchaseId || storedRefund.Mode != mode ||
                storedRefund.GatewayPaymentId != paymentId || storedRefund.Amount != refund.Amount ||
                !IsFinancialEnvironmentAllowed(mode))
                return Conflict(new { message = "Refund context changed; reconcile before retrying." });

            if (!string.IsNullOrWhiteSpace(storedRefund.GatewayRefundId) &&
                !storedRefund.GatewayRefundId.StartsWith("REQUESTED-", StringComparison.Ordinal) &&
                storedRefund.GatewayRefundId != result.RefundId)
            {
                await resultTx.RollbackAsync();
                return Conflict(new
                {
                    message = "Refund gateway ID differs from the previously recorded refund. Manual reconciliation required.",
                    refundId = storedRefund.Id,
                    purchaseId,
                    idempotencyKey = requestKey,
                    requiresReconciliation = true
                });
            }

            storedRefund.GatewayRefundId = result.RefundId;
            if (storedRefund.Status != "processed" &&
                storedRefund.Status != "failed")
            {
                // An unknown status is not proof of failure. Keep the
                // reservation until the gateway outcome is reconciled.
                if (result.Status == "processed" ||
                    result.Status == "failed" ||
                    result.Status == "pending" ||
                    result.Status == "created")
                    storedRefund.Status = result.Status;
                if (result.Status == "processed")
                    storedRefund.CompletedAt ??= DateTime.UtcNow;
            }

            await _db.SaveChangesAsync();
            await resultTx.CommitAsync();

            return Ok(new
            {
                storedRefund.Id,
                storedRefund.GatewayRefundId,
                storedRefund.GatewayPaymentId,
                storedRefund.Amount,
                storedRefund.Status,
                purchaseId,
                idempotencyKey = requestKey,
                mode = storedRefund.Mode,
                isSandbox = storedRefund.Mode == "Test",
                requiresReconciliation = storedRefund.Status != "processed" && storedRefund.Status != "failed"
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "CMS refund outcome requires reconciliation. RefundId={RefundId}, PurchaseId={PurchaseId}",
                refund.Id, purchaseId);

            // A timeout, lost response, or failed database update does NOT
            // prove Cashfree rejected the refund. Keep the reserved record
            // for manual/webhook reconciliation; never issue a blind retry.
            return StatusCode(502, new
            {
                message = "Refund outcome is uncertain. Check Cashfree and reconcile this request before retrying.",
                refundId = refund.Id,
                purchaseId,
                idempotencyKey = requestKey,
                requiresReconciliation = true
            });
        }
    }

    // =================================================
    // CMS REFUND RECONCILIATION - SUPERADMIN ONLY
    // =================================================
    // Read-only Cashfree lookup: this endpoint NEVER issues a new refund.
    [HttpPost("refunds/{refundId:long}/reconcile")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> ReconcileRefund(long refundId)
    {
        if (refundId <= 0)
            return BadRequest(new { message = "A valid refund ID is required." });

        var snapshot = await _db.CmsSubscriptionRefunds.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == refundId);
        if (snapshot == null)
            return NotFound(new { message = "CMS refund not found." });

        var purchase = await _db.SubscriptionPurchases.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == snapshot.SubscriptionPurchaseId);
        if (purchase == null ||
            string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
            !IsFinancialEnvironmentAllowed(purchase.GatewayMode) ||
            !purchase.IsGatewayPaymentVerified || purchase.HospitalId != snapshot.HospitalId ||
            purchase.GatewayMode != snapshot.Mode ||
            purchase.GatewayPaymentId != snapshot.GatewayPaymentId)
            return Conflict(new
            {
                message = "Original CMS payment identity or merchant mode cannot be verified. Manual review required."
            });

        // A REQUESTED-* ID is only a local reservation. An amount-only match
        // cannot safely prove which Cashfree refund belongs to this request.
        if (string.IsNullOrWhiteSpace(snapshot.GatewayRefundId) ||
            snapshot.GatewayRefundId.StartsWith("REQUESTED-", StringComparison.Ordinal))
            return Conflict(new
            {
                message = "Refund has no confirmed Cashfree ID. Review Cashfree refunds for the original payment and link the correct ID through an audited manual recovery process.",
                refundId = snapshot.Id,
                requiresManualReview = true
            });

        if (purchase.CashfreeCredentialId is null or <= 0 || string.IsNullOrWhiteSpace(purchase.GatewayOrderId))
            return Conflict(new { message = "Original Cashfree credential or order missing." });
        (string RefundId, string PaymentId, decimal Amount, string Status) gatewayRefund;
        try
        {
            var remote = await _gateway.FetchRefundAsync(snapshot.Mode, purchase.GatewayOrderId,
                snapshot.GatewayRefundId, purchase.CashfreeCredentialId.Value);
            gatewayRefund = (GatewayText(remote, "refund_id"), GatewayText(remote, "cf_payment_id"),
                remote.GetProperty("refund_amount").GetDecimal(), NormalizeRefundStatus(GatewayText(remote, "refund_status")));
            if (GatewayText(remote, "refund_currency") != "INR")
                return Conflict(new { message = "Refund currency mismatch." });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CMS refund lookup failed. RefundId={RefundId}", refundId);
            return StatusCode(502, new { message = "Unable to confirm refund; no local status changed." });
        }
        if (gatewayRefund.RefundId != snapshot.GatewayRefundId ||
            gatewayRefund.PaymentId != snapshot.GatewayPaymentId || gatewayRefund.Amount != snapshot.Amount)
            return Conflict(new { message = "Refund identity or amount mismatch." });

        if (gatewayRefund.Status is not ("created" or "pending" or "processed" or "failed"))
            return Conflict(new
            {
                message = "Unknown gateway refund status. Manual review required.",
                refundId,
                gatewayStatus = gatewayRefund.Status
            });

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var locked = (await _db.CmsSubscriptionRefunds
            .FromSqlInterpolated(
                $"SELECT * FROM CmsSubscriptionRefunds WHERE Id = {refundId} FOR UPDATE")
            .ToListAsync())
            .SingleOrDefault();

        if (locked == null ||
            locked.SubscriptionPurchaseId != snapshot.SubscriptionPurchaseId ||
            locked.GatewayRefundId != snapshot.GatewayRefundId ||
            locked.GatewayPaymentId != snapshot.GatewayPaymentId ||
            locked.Mode != snapshot.Mode ||
            locked.Amount != snapshot.Amount)
            return Conflict(new
            {
                message = "Refund changed during reconciliation. Retry after reviewing the record.",
                refundId
            });

        if (!await _db.SubscriptionPurchases.AsNoTracking().AnyAsync(x =>
                x.Id == purchase.Id && x.HospitalId == purchase.HospitalId &&
                x.GatewayMode == snapshot.Mode && x.GatewayOrderId == purchase.GatewayOrderId &&
                x.GatewayPaymentId == snapshot.GatewayPaymentId &&
                x.CashfreeCredentialId == purchase.CashfreeCredentialId && x.IsGatewayPaymentVerified))
            return Conflict(new { message = "Original purchase changed during reconciliation." });

        // Never let an older gateway observation undo a processed refund.
        if (locked.Status == "processed" && gatewayRefund.Status != "processed")
            return Conflict(new
            {
                message = "Local refund is already processed but the gateway returned a different status. Manual review required.",
                refundId,
                localStatus = locked.Status,
                gatewayStatus = gatewayRefund.Status
            });

        // A previously failed refund unexpectedly becoming processed needs
        // manual verification, not an automatic accounting change.
        if (locked.Status == "failed" && gatewayRefund.Status != "failed")
            return Conflict(new
            {
                message = "A terminal failed refund has a conflicting gateway status. Manual review required.",
                refundId,
                localStatus = locked.Status,
                gatewayStatus = gatewayRefund.Status
            });

        locked.Status = gatewayRefund.Status;
        if (locked.Status == "processed")
            locked.CompletedAt ??= DateTime.UtcNow;

        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            refundId = locked.Id,
            purchaseId = locked.SubscriptionPurchaseId,
            gatewayRefundId = locked.GatewayRefundId,
            status = locked.Status,
            completedAt = locked.CompletedAt,
            mode = locked.Mode,
            isSandbox = locked.Mode == "Test",
            requiresReconciliation = locked.Status is not ("processed" or "failed")
        });
    }

    private static string NormalizeRefundStatus(string status) => status switch
    {
        "SUCCESS" => "processed",
        "FAILED" => "failed",
        "PENDING" => "pending",
        _ => "requested"
    };
}
