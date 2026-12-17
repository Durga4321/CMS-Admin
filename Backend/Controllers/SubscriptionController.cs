using System.Linq;
using AuthDemo.Services;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Data;
using System.Security.Cryptography;
using System.Text;

namespace AuthDemo.Controllers;

[ApiController]
[Route("api/subscriptions")]
public class SubscriptionController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IWebHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly PaymentMerchantRouter _merchantRouter;
    private readonly ILogger<SubscriptionController>? _logger;

    public SubscriptionController(
        AppDbContext context,
        IWebHostEnvironment environment,
        IConfiguration configuration,
        PaymentMerchantRouter? merchantRouter = null,
        ILogger<SubscriptionController>? logger = null)
    {
        _context = context;
        _environment = environment;
        _configuration = configuration;
        _merchantRouter = merchantRouter ?? new PaymentMerchantRouter(context);
        _logger = logger;
    }

    // Subscription dashboard alerts are exclusively targeted at SuperAdmin.
    // They are saved in the same transaction as the triggering change whenever possible.
    private void QueueSuperAdminSubscriptionNotification(string title, string message)
    {
        _context.Notifications.Add(new Notification
        {
            Title = title,
            Message = message,
            TargetRoles = "SuperAdmin",
            TargetUsers = null,
            PatientId = null,
            IsRead = false,
            IsSent = true,
            CreatedAt = DateTime.UtcNow
        });
    }

    // ============================================================
    // PAYMENTS - REQUIRE VERIFIED CMS CASHFREE PAYMENT
    // A simulated Paid status is not proof of captured payment.
    // This guard must be used by both renewal and upgrade activation.
    // ============================================================
    private bool IsFinancialEnvironmentAllowed(string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, _context, mode, _environment);

    private async Task<bool> HasVerifiedCmsGatewayPaymentAsync(SubscriptionPurchase purchase)
    {
        if (!purchase.HasVerifiedCashfreePayment || purchase.PaymentStatus != "Paid" || !purchase.PaidAt.HasValue ||
            !purchase.IsGatewayPaymentVerified || !purchase.GatewayVerifiedAt.HasValue ||
            !IsFinancialEnvironmentAllowed(purchase.GatewayMode) ||
            purchase.CashfreeCredentialId is null or <= 0 || purchase.Amount <= 0m ||
            decimal.Round(purchase.Amount, 2) != purchase.Amount ||
            string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
            string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
            !purchase.PurchasedIncludesCms || !IsValidDuration(purchase.PurchasedDurationMonths) ||
            purchase.PurchasedMaxBranches < 1 || purchase.PurchasedDailyAppointmentLimit < 1)
            return false;

        var credential = await _context.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == purchase.CashfreeCredentialId &&
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == purchase.GatewayMode);
        if (credential == null || !credential.HasStoredCredentials() ||
            !PaymentModePolicy.IsModeAllowed(purchase.GatewayMode, credential.Mode) || !credential.IsVerified)
            return false;

        // Refunded, disputed or reserved funds cannot authorize a new entitlement.
        return !await _context.CmsSubscriptionRefunds.AnyAsync(x =>
                   x.SubscriptionPurchaseId == purchase.Id && x.Status != "failed") &&
               !await _context.CmsSubscriptionDisputes.AnyAsync(x =>
                   x.SubscriptionPurchaseId == purchase.Id || x.GatewayPaymentId == purchase.GatewayPaymentId);
    }

    private async Task<string?> GetReadyGatewayModeAsync()
    {
        // Use the same merchant and credential eligibility checks as new orders.
        // Do not automatically enable a merchant or bypass credential verification.
        try
        {
            var (merchant, _) = await _merchantRouter.GetSubscriptionMerchantContextAsync(
                HttpContext.RequestAborted);

            // Preserve the separate Sandbox database guard for financial operations.
            return IsFinancialEnvironmentAllowed(merchant.Mode) ? merchant.Mode : null;
        }
        catch (InvalidOperationException)
        {
            // Missing, disabled, unverified or conflicting merchant configuration
            // must fail closed. Do not disclose internal configuration publicly.
            return null;
        }
        catch (CryptographicException ex)
        {
            // Previously encrypted credentials can become unreadable if Data Protection
            // keys rotate across hosts; fail closed instead of returning HTTP 500.
            _logger?.LogWarning(ex, "Unable to decrypt CMS owner Cashfree credentials while checking payment methods.");
            return null;
        }
    }

    // ============================================================
    // PUBLIC - ACTIVE SUBSCRIPTION PLANS (NO LOGIN REQUIRED)
    // GET /api/subscriptions/public/plans
    // ============================================================

    [AllowAnonymous]
    [HttpGet("public/plans")]
    public async Task<IActionResult> GetPublicPlans()
    {
        var plans = await _context.SubscriptionPlans
            .AsNoTracking()
            .Where(x => x.IsActive && x.IncludesCms && x.Price > 0 &&
                        (x.DurationMonths == 1 || x.DurationMonths == 3 ||
                         x.DurationMonths == 6 || x.DurationMonths == 12))
            .OrderBy(x => x.Price)
            .ThenBy(x => x.DurationMonths)
            .Select(x => new
            {
                id = x.Id,
                name = x.Name,
                planType = x.PlanType,
                price = x.Price,
                durationMonths = x.DurationMonths,
                includesCms = x.IncludesCms,
                includesLab = x.IncludesLab,
                includesPharmacy = x.IncludesPharmacy,
                maxBranches = x.MaxBranches,
                dailyAppointmentLimit = x.DailyAppointmentLimit
            })
            .ToListAsync();

        return Ok(plans);
    }

    // ============================================================
    // SUPER ADMIN - GET ALL SUBSCRIPTION PLANS
    // ============================================================

    [Authorize(Roles = "SuperAdmin")]
    [HttpGet("plans")]
    [HttpGet("admin/plans")]
    public async Task<IActionResult> Plans()
    {
        var plans = await _context.SubscriptionPlans
            .AsNoTracking()
            .OrderBy(x => x.PlanType)
            .ThenBy(x => x.DurationMonths)
            .ThenBy(x => x.Price)
            .ToListAsync();

        return Ok(plans);
    }

    // ============================================================
    // SUPER ADMIN - CREATE SUBSCRIPTION PLAN
    // ============================================================

    [Authorize(Roles = "SuperAdmin")]
    [HttpPost("plans")]
    [HttpPost("admin/plans")]
    public async Task<IActionResult> CreatePlan(
        PlanUpsertDto dto)
    {
        var validation = ValidatePlan(dto);
        if (validation != null) return BadRequest(new { message = validation });

        // Database unique index must cover PlanType + all module flags + duration.
        // Serializable isolation adds protection against concurrent requests.
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable);

        var planType = NormalizePlanType(dto.PlanType)!;
        if (await _context.SubscriptionPlans.AnyAsync(x =>
            x.PlanType == planType &&
            x.IncludesCms == dto.IncludesCms &&
            x.IncludesLab == dto.IncludesLab &&
            x.IncludesPharmacy == dto.IncludesPharmacy &&
            x.DurationMonths == dto.DurationMonths))
            return Conflict(new { message = "This plan type, module combination and duration already exists. Update its price instead." });

        var plan = new SubscriptionPlan
        {
            Name = dto.Name.Trim(),
            PlanType = planType,
            DurationMonths = dto.DurationMonths,
            IncludesCms = true,
            IncludesLab = dto.IncludesLab,
            IncludesPharmacy = dto.IncludesPharmacy,
            Price = dto.Price,
            MaxBranches = dto.MaxBranches,
            DailyAppointmentLimit = dto.DailyAppointmentLimit,
            IsActive = dto.IsActive
        };

        _context.SubscriptionPlans.Add(plan);

        try
        {
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (IsPlanDuplicateKeyViolation(ex))
        {
            await transaction.RollbackAsync();
            return Conflict(new
            {
                message = "This plan type, module combination and duration already exists. Update its price instead."
            });
        }

        return Ok(plan);
    }

    // ============================================================
    // SUPER ADMIN - UPDATE SUBSCRIPTION PLAN
    // ============================================================

    [Authorize(Roles = "SuperAdmin")]
    [HttpPut("plans/{id:int}")]
    [HttpPut("admin/plans/{id:int}")]
    public async Task<IActionResult> UpdatePlan(
        int id,
        PlanUpsertDto dto)
    {
        var plan = await _context.SubscriptionPlans
            .FindAsync(id);

        if (plan == null)
        {
            return NotFound(new
            {
                message = "Subscription plan not found."
            });
        }

        var validation = ValidatePlan(dto);
        if (validation != null) return BadRequest(new { message = validation });

        // Purchased plans must not be repurposed into a different module combination.
        // Keep their original duration and entitlements for historical references.
        if (!string.Equals(plan.PlanType, NormalizePlanType(dto.PlanType), StringComparison.OrdinalIgnoreCase) ||
            !plan.IncludesCms ||
            plan.DurationMonths != dto.DurationMonths ||
            plan.IncludesLab != dto.IncludesLab ||
            plan.IncludesPharmacy != dto.IncludesPharmacy)
            return Conflict(new { message = "Plan type, module combination and duration cannot be changed. Edit price/status or create another plan." });

        plan.Name = dto.Name.Trim();
        plan.Price = dto.Price;
        plan.MaxBranches = dto.MaxBranches;
        plan.DailyAppointmentLimit = dto.DailyAppointmentLimit;
        plan.IsActive = dto.IsActive;
        plan.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsPlanDuplicateKeyViolation(ex))
        {
            return Conflict(new
            {
                message = "This plan type, module combination and duration already exists. Update its price instead."
            });
        }

        return Ok(plan);
    }

    // SUPER ADMIN - UPDATE ONLY PRICE / ACTIVE STATUS
    [Authorize(Roles = "SuperAdmin")]
    [HttpPut("admin/plans/{id:int}/price")]
    public async Task<IActionResult> UpdatePlanPrice(int id, [FromBody] PlanPriceDto dto)
    {
        var plan = await _context.SubscriptionPlans.FindAsync(id);
        if (plan == null) return NotFound(new { message = "Plan not found." });
        if (dto == null || dto.Price < 0.01m || dto.Price > 999999999m)
            return BadRequest(new { message = "Price must be between 0.01 and 999999999." });
        if (!plan.IncludesCms || !IsValidDuration(plan.DurationMonths))
            return Conflict(new { message = "This legacy plan is not a valid CMS subscription offering." });
        plan.Price = dto.Price;
        if (dto.IsActive.HasValue) plan.IsActive = dto.IsActive.Value;
        plan.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return Ok(plan);
    }

    public sealed class PlanPriceDto
    {
        public decimal Price { get; set; }
        public bool? IsActive { get; set; }
    }

    public sealed class PlanUpsertDto
    {
        public string PlanType { get; set; } = "Basic";
        public string Name { get; set; } = string.Empty;
        public int DurationMonths { get; set; }
        public bool IncludesCms { get; set; } = true;
        public bool IncludesLab { get; set; }
        public bool IncludesPharmacy { get; set; }
        public decimal Price { get; set; }
        public int MaxBranches { get; set; } = 1;
        public int DailyAppointmentLimit { get; set; } = 20;
        public bool IsActive { get; set; } = true;
    }

    private static string? ValidatePlan(PlanUpsertDto? dto)
    {
        if (dto == null) return "Plan details are required.";
        if (NormalizePlanType(dto.PlanType) == null)
            return "Plan type must be Basic, Super, or Premium.";
        if (string.IsNullOrWhiteSpace(dto.Name) || dto.Name.Trim().Length > 120)
            return "Plan name is required (maximum 120 characters).";
        if (dto.DurationMonths != 1 && dto.DurationMonths != 3 &&
            dto.DurationMonths != 6 && dto.DurationMonths != 12)
            return "Duration must be 1, 3, 6, or 12 months.";
        if (!dto.IncludesCms) return "CMS is mandatory for every plan.";
        if (dto.MaxBranches < 1 || dto.MaxBranches > 10000) return "MaxBranches must be between 1 and 10000.";
        if (dto.DailyAppointmentLimit < 1 || dto.DailyAppointmentLimit > 1000000) return "DailyAppointmentLimit must be between 1 and 1000000.";
        if (dto.Price < 0.01m || dto.Price > 999999999m)
            return "Price must be between 0.01 and 999999999.";
        return null;
    }

    // The database unique index is the final guard against simultaneous inserts.
    // Only translate violations of the subscription-plan combination index into 409;
    // other database failures must not be misreported as duplicate plans.
    private static bool IsPlanDuplicateKeyViolation(DbUpdateException exception)
    {
        var mysqlException = exception.GetBaseException() as MySqlConnector.MySqlException;
        if (mysqlException == null || mysqlException.Number != 1062)
            return false;

        return mysqlException.Message.Contains(
            "IX_SubscriptionPlans_PlanType_IncludesCms_IncludesLab_IncludesPh",
            StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizePlanType(string? value)
    {
        if (string.Equals(value?.Trim(), "Basic", StringComparison.OrdinalIgnoreCase)) return "Basic";
        if (string.Equals(value?.Trim(), "Super", StringComparison.OrdinalIgnoreCase)) return "Super";
        if (string.Equals(value?.Trim(), "Premium", StringComparison.OrdinalIgnoreCase)) return "Premium";
        return null;
    }

    // ============================================================
    // SUPER ADMIN - GET ALL CLINIC SUBSCRIPTIONS
    // ============================================================

    [Authorize(Roles = "SuperAdmin")]
    [HttpGet("all")]
    public async Task<IActionResult> All()
    {
        var subscriptions =
            await _context.ClinicSubscriptions
                .AsNoTracking()

                .Include(x => x.Hospital)

                .Include(x => x.SubscriptionPlan)

                .OrderByDescending(x => x.CreatedAt)

                .Select(x => new
                {
                    x.Id,

                    x.HospitalId,

                    clinicName =
                        x.Hospital != null
                            ? x.Hospital.Name
                            : null,

                    x.SubscriptionPlanId,

                    planName =
                        x.SubscriptionPlan != null
                            ? x.SubscriptionPlan.Name
                            : null,
                    planType = x.SubscriptionPlan != null ? x.SubscriptionPlan.PlanType : null,

                    x.StartDate,

                    x.EndDate,

                    x.Amount,

                    x.Status,

                    x.IncludesCms,
                    x.IncludesLab,
                    x.IncludesPharmacy,
                    x.PurchasedMaxBranches,
                    x.PurchasedDailyAppointmentLimit
                })

                .ToListAsync();

        return Ok(subscriptions);
    }

    // ============================================================
    // CLINIC USERS - GET CURRENT CLINIC SUBSCRIPTION
    // ============================================================

    [Authorize(Roles = "Admin,Doctor,Receptionist,LabTechnician")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("my")]
    public async Task<IActionResult> My()
    {
        var userId = GetCurrentUserId();
        var currentUser = await _context.Users.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == userId && x.IsActive);
        if (currentUser == null) return Unauthorized();

        var hospitalId = currentUser.HospitalId ?? 0;
        var isAdmin = User.IsInRole("Admin") && currentUser.Role == "Admin";
        if (hospitalId <= 0)
        {
            return Ok(new
            {
                active = false,
                onboardingRequired = true,
                paidAmount = (decimal?)null,
                paymentStatus = (string?)null,
                paymentReference = (string?)null,
                lastPaymentDate = (DateTime?)null,
                paidAt = (DateTime?)null,
                isGatewayPaymentVerified = (bool?)null,
                gatewayMode = (string?)null,
                subscriptionStatus = "OnboardingRequired",
                hasSubscriptionHistory = false,
                currentSubscription = (object?)null,
                pendingPurchase = (object?)null,
                allowedActions = new { purchase = false, renew = false, upgrade = false, resumePayment = false, checkPaymentStatus = false },
                includesCms = false,
                includesLab = false,
                includesPharmacy = false,
                message = "Clinic assignment not found."
            });
        }

        var now = DateTime.UtcNow;
        var clinicSubscriptions = _context.ClinicSubscriptions.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId);
        var details = clinicSubscriptions.Select(x => new
        {
            subscriptionId = x.Id,
            hospitalId = x.HospitalId,
            x.StartDate,
            x.EndDate,
            x.Amount,
            x.Status,
            x.SupersededAt,
            includesCms = x.IncludesCms,
            includesLab = x.IncludesLab,
            includesPharmacy = x.IncludesPharmacy,
            maxBranches = x.PurchasedMaxBranches,
            dailyAppointmentLimit = x.PurchasedDailyAppointmentLimit,
            planId = x.SubscriptionPlanId,
            planName = x.SubscriptionPlan != null ? x.SubscriptionPlan.Name : null,
            planType = x.SubscriptionPlan != null ? x.SubscriptionPlan.PlanType : null,
            durationMonths = x.SubscriptionPlan != null ? x.SubscriptionPlan.DurationMonths : (int?)null
        });
        var current = await details.Where(x => x.Status == "Active" &&
                x.StartDate <= now && x.EndDate > now && x.SupersededAt == null)
            .OrderByDescending(x => x.StartDate).ThenByDescending(x => x.subscriptionId)
            .FirstOrDefaultAsync();
        var latest = await details.OrderByDescending(x => x.EndDate)
            .ThenByDescending(x => x.subscriptionId).FirstOrDefaultAsync();
        var scheduled = await details.Where(x => x.Status == "Active" &&
                x.StartDate > now && x.EndDate > x.StartDate && x.SupersededAt == null)
            .OrderBy(x => x.StartDate).ThenBy(x => x.subscriptionId).FirstOrDefaultAsync();

        // Scope payment information to the authenticated Admin. Clinic-wide
        // unresolved purchases block another checkout, even if made by a different Admin.
        var unresolved = UnresolvedPurchases(hospitalId, userId);
        var hasUnresolvedPurchase = isAdmin && await unresolved.AnyAsync();
        var pending = isAdmin ? await unresolved.Where(x => x.AdminUserId == userId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new
            {
                purchaseId = x.Id,
                x.PurchaseType,
                planId = x.SubscriptionPlanId,
                planName = x.SubscriptionPlan != null ? x.SubscriptionPlan.Name : null,
                x.Amount,
                x.PaymentMethod,
                x.PaymentStatus,
                x.IsGatewayPaymentVerified,
                x.CreatedAt,
                x.PaidAt
            }).FirstOrDefaultAsync() : null;
        var hasHistory = latest != null || (isAdmin && await _context.SubscriptionPurchases.AsNoTracking()
            .AnyAsync(x => x.HospitalId == hospitalId && x.ActivatedAt != null));
        var lifecycle = current != null ? "Active" : scheduled != null ? "Scheduled" :
            !hasHistory ? "NeverSubscribed" : latest != null && latest.EndDate <= now &&
            (latest.Status == "Active" || latest.Status == "Expired") ? "Expired" : "Inactive";
        var pendingStatus = pending?.PurchaseType switch
        {
            "Initial" => "PendingPurchase",
            "Renewal" => "PendingRenewal",
            "Upgrade" => "PendingUpgrade",
            _ => hasUnresolvedPurchase ? "PendingReview" : null
        };
        var canManage = isAdmin && currentUser.EmailVerified && !currentUser.MustChangePassword;
        var canCheckout = canManage && !hasUnresolvedPurchase;
        var tier = Tier(current?.planType);
        var canUpgrade = canCheckout && current != null && scheduled == null && tier > 0 && tier < 3;
        var active = current != null;

        // Clinic details are scoped to the authenticated user's assigned hospital.
        var ct = HttpContext.RequestAborted;
        var clinicName = await _context.Hospitals.AsNoTracking()
            .Where(x => x.Id == hospitalId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync(ct);

        // Admin contact and purchase information must not be exposed to staff.
        // Resolve the mapped address property without assuming a particular
        // Hospital model revision. Do not substitute an Admin's personal address.
        string? clinicAddress = null;
        if (isAdmin)
        {
            var hospitalModel = _context.Hospitals.EntityType;
            var addressProperty = new[] { "Address", "FullAddress", "FinalAddress" }
                .FirstOrDefault(name => hospitalModel.FindProperty(name)?.ClrType == typeof(string));
            if (addressProperty != null)
            {
                clinicAddress = await _context.Hospitals.AsNoTracking()
                    .Where(x => x.Id == hospitalId)
                    .Select(x => EF.Property<string>(x, addressProperty))
                    .FirstOrDefaultAsync(ct);
            }
        }

        var currentPurchase = isAdmin && current != null
            ? await FindMatchedPurchaseAsync(current.subscriptionId, current.planId, current.Amount, hospitalId, userId, ct)
            : null;
        var scheduledPurchase = isAdmin && scheduled != null
            ? await FindMatchedPurchaseAsync(scheduled.subscriptionId, scheduled.planId, scheduled.Amount, hospitalId, userId, ct)
            : null;

        var scheduledDetails = scheduled == null ? null : new
        {
            scheduled.subscriptionId,
            scheduled.hospitalId,
            scheduled.StartDate,
            scheduled.EndDate,
            scheduled.Amount,
            scheduled.Status,
            scheduled.SupersededAt,
            scheduled.includesCms,
            scheduled.includesLab,
            scheduled.includesPharmacy,
            scheduled.maxBranches,
            scheduled.dailyAppointmentLimit,
            scheduled.planId,
            scheduled.planName,
            scheduled.planType,
            scheduled.durationMonths,
            purchaseId = scheduledPurchase?.PurchaseId,
            purchaseType = scheduledPurchase?.PurchaseType,
            paymentMethod = scheduledPurchase?.PaymentMethod,
            paidAmount = scheduledPurchase?.PaidAmount,
            paymentStatus = scheduledPurchase?.PaymentStatus,
            paymentReference = scheduledPurchase?.PaymentReference,
            lastPaymentDate = scheduledPurchase?.LastPaymentDate,
            paidAt = scheduledPurchase?.LastPaymentDate,
            isGatewayPaymentVerified = scheduledPurchase?.IsGatewayPaymentVerified,
            gatewayMode = scheduledPurchase?.GatewayMode
        };

        return Ok(new
        {
            active,
            onboardingRequired = false,
            hospitalId,
            clinicId = hospitalId,
            clinicName,
            adminName = isAdmin ? currentUser.Name : null,
            email = isAdmin ? currentUser.Email : null,
            mobileNumber = isAdmin ? currentUser.MobileNumber : null,
            address = clinicAddress,
            paymentMethod = currentPurchase?.PaymentMethod,
            purchaseType = currentPurchase?.PurchaseType,
            recordSource = currentPurchase?.PurchaseType,
            activePurchaseId = currentPurchase?.PurchaseId,
            paidAmount = currentPurchase?.PaidAmount,
            paymentStatus = currentPurchase?.PaymentStatus,
            paymentReference = currentPurchase?.PaymentReference,
            lastPaymentDate = currentPurchase?.LastPaymentDate,
            paidAt = currentPurchase?.LastPaymentDate,
            isGatewayPaymentVerified = currentPurchase?.IsGatewayPaymentVerified,
            gatewayMode = currentPurchase?.GatewayMode,
            subscriptionStatus = lifecycle,
            pendingStatus,
            hasSubscriptionHistory = hasHistory,
            hasUnresolvedPurchase,
            currentSubscription = current,
            previousSubscription = current == null ? latest : null,
            scheduledSubscription = scheduledDetails,
            pendingPurchase = pending,
            allowedActions = new
            {
                purchase = canCheckout && lifecycle == "NeverSubscribed",
                renew = canCheckout && scheduled == null && (lifecycle == "Active" || lifecycle == "Expired"),
                upgrade = canUpgrade,
                resumePayment = canManage && pending != null &&
                    (pending.PaymentStatus == "Pending" || pending.PaymentStatus == "Failed"),
                checkPaymentStatus = isAdmin && pending != null
            },
            // Keep legacy top-level fields for existing module access checks.
            subscriptionId = current?.subscriptionId,
            startDate = current?.StartDate,
            endDate = current?.EndDate,
            amount = current?.Amount,
            status = current?.Status,
            includesCms = current?.includesCms ?? false,
            includesLab = current?.includesLab ?? false,
            includesPharmacy = current?.includesPharmacy ?? false,
            maxBranches = current?.maxBranches,
            dailyAppointmentLimit = current?.dailyAppointmentLimit,
            planId = current?.planId,
            planName = current?.planName,
            planType = current?.planType,
            durationMonths = current?.durationMonths,
            message = active ? "Active subscription found." : "No active subscription assigned to this clinic."
        });
    }

    private sealed record MatchedSubscriptionPurchase(
        int PurchaseId,
        string? PaymentMethod,
        string PurchaseType,
        decimal PaidAmount,
        string PaymentStatus,
        string? PaymentReference,
        DateTime? LastPaymentDate,
        bool IsGatewayPaymentVerified,
        string? GatewayMode);

    // The existing activation paths use the same UTC instant for the
    // subscription CreatedAt and the purchase ActivatedAt. Match that instant,
    // plan, clinic, creator and amount; fail closed unless uniquely matched.
    private async Task<MatchedSubscriptionPurchase?> FindMatchedPurchaseAsync(
        int subscriptionId, int planId, decimal amount, int hospitalId, int adminUserId, CancellationToken ct)
    {
        var subscriptionKey = await _context.ClinicSubscriptions.AsNoTracking()
            .Where(x => x.Id == subscriptionId && x.HospitalId == hospitalId)
            .Select(x => new { x.CreatedAt, x.CreatedByUserId })
            .FirstOrDefaultAsync(ct);
        if (subscriptionKey == null || subscriptionKey.CreatedByUserId != adminUserId)
            return null;

        var matchingPurchases = await _context.SubscriptionPurchases.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.AdminUserId == adminUserId &&
                x.SubscriptionPlanId == planId && x.Amount == amount &&
                x.ActivatedAt == subscriptionKey.CreatedAt && x.PaymentStatus == "Paid" &&
                x.IsGatewayPaymentVerified &&
                (x.PurchaseType == "Initial" || x.PurchaseType == "Renewal" || x.PurchaseType == "Upgrade"))
            .Select(x => new
            {
                x.Id,
                x.PaymentMethod,
                x.PurchaseType,
                x.Amount,
                x.PaymentStatus,
                x.GatewayPaymentId,
                x.TransactionReference,
                x.PaidAt,
                x.IsGatewayPaymentVerified,
                x.GatewayMode
            })
            .Take(2).ToListAsync(ct);
        if (matchingPurchases.Count != 1)
            return null;

        var matched = matchingPurchases[0];
        var reference = !string.IsNullOrWhiteSpace(matched.GatewayPaymentId)
            ? matched.GatewayPaymentId
            : matched.TransactionReference;
        var paidAtUtc = matched.PaidAt.HasValue
            ? DateTime.SpecifyKind(matched.PaidAt.Value, DateTimeKind.Utc)
            : (DateTime?)null;

        // Report the captured purchase amount, not the gross plan price
        // or cumulative payments. Test mode does not collect real money.
        return new MatchedSubscriptionPurchase(
            matched.Id,
            matched.PaymentMethod,
            matched.PurchaseType,
            matched.Amount,
            matched.PaymentStatus,
            reference,
            paidAtUtc,
            matched.IsGatewayPaymentVerified,
            matched.GatewayMode);
    }

    // ============================================================
    // CLINIC SUBSCRIPTION DETAILS BY HOSPITAL ID
    // GET /api/clinic-subscriptions/{hospitalId}
    // Compatibility endpoint for the Admin Console.
    // ============================================================
    [Authorize(Roles = "SuperAdmin,Admin,Doctor,Receptionist,LabTechnician")]
    [HttpGet("~/api/clinic-subscriptions/{hospitalId:int}")]
    public async Task<IActionResult> GetClinicSubscription(int hospitalId)
    {
        if (hospitalId <= 0)
            return BadRequest(new { message = "Valid hospital ID is required." });

        // A clinic user may read only their own clinic subscription.
        // SuperAdmin can inspect any clinic.
        if (!User.IsInRole("SuperAdmin"))
        {
            var assignedHospitalId = await _context.Users.AsNoTracking()
                .Where(x => x.Id == GetCurrentUserId() && x.IsActive)
                .Select(x => x.HospitalId)
                .FirstOrDefaultAsync();
            if (assignedHospitalId != hospitalId)
            {
                return Forbid();
            }
        }

        var now = DateTime.UtcNow;
        var subscription = await _context.ClinicSubscriptions
            .AsNoTracking()
            .Where(x => x.HospitalId == hospitalId &&
                        x.Status == "Active" &&
                        x.StartDate <= now &&
                        x.EndDate > now && x.SupersededAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                id = x.Id,
                subscriptionId = x.Id,
                hospitalId = x.HospitalId,
                clinicName = x.Hospital != null ? x.Hospital.Name : null,
                subscriptionPlanId = x.SubscriptionPlanId,
                planId = x.SubscriptionPlanId,
                planName = x.SubscriptionPlan != null ? x.SubscriptionPlan.Name : null,
                planType = x.SubscriptionPlan != null ? x.SubscriptionPlan.PlanType : null,
                x.StartDate,
                x.EndDate,
                x.Amount,
                x.Status,
                x.IncludesCms,
                x.IncludesLab,
                x.IncludesPharmacy,
                maxBranches = x.PurchasedMaxBranches,
                dailyAppointmentLimit = x.PurchasedDailyAppointmentLimit,
                active = true
            })
            .FirstOrDefaultAsync();

        if (subscription == null)
            return NotFound(new { message = "No current active subscription found for this clinic." });

        return Ok(subscription);
    }


    private IQueryable<SubscriptionPurchase> UnresolvedPurchases(int hospitalId, int adminId) =>
        _context.SubscriptionPurchases.AsNoTracking().Where(x =>
            (x.HospitalId == hospitalId || (x.HospitalId == null && x.AdminUserId == adminId)) &&
            x.ActivatedAt == null &&
            (x.PurchaseType == "Initial" || x.PurchaseType == "Renewal" || x.PurchaseType == "Upgrade"));

    // All checkout paths acquire the same clinic lock inside a serializable transaction.
    private async Task<bool> LockClinicAsync(int hospitalId) =>
        (await _context.Hospitals.FromSqlInterpolated(
            $"SELECT * FROM Hospitals WHERE Id = {hospitalId} FOR UPDATE")
            .AsNoTracking().ToListAsync()).Count > 0;

    private async Task<IActionResult?> CheckUnresolvedAsync(int hospitalId, int adminId)
    {
        var existing = await UnresolvedPurchases(hospitalId, adminId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync();
        if (existing == null) return null;
        return Conflict(new
        {
            message = "An unresolved subscription purchase exists. Resolve it before starting another checkout.",
            purchaseId = existing.AdminUserId == adminId ? (int?)existing.Id : null,
            paymentStatus = existing.AdminUserId == adminId ? existing.PaymentStatus : null,
            purchaseType = existing.AdminUserId == adminId ? existing.PurchaseType : null,
            requiresReview = existing.AdminUserId != adminId
        });
    }

    [Authorize(Roles = "Admin")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("history")]
    public async Task<IActionResult> PurchaseHistory([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var admin = await _context.Users.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == GetCurrentUserId() && x.IsActive && x.Role == "Admin");
        if (admin == null) return Unauthorized();
        if (page < 1 || page > 100000 || pageSize < 1 || pageSize > 100)
            return BadRequest(new { message = "Invalid pagination." });
        var query = _context.SubscriptionPurchases.AsNoTracking().Where(x =>
            x.AdminUserId == admin.Id && (x.HospitalId == null || x.HospitalId == admin.HospitalId));
        var totalCount = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(x => new
            {
                purchaseId = x.Id,
                x.PurchaseType,
                x.HospitalId,
                x.SubscriptionPlanId,
                planName = x.SubscriptionPlan.Name,
                planType = x.SubscriptionPlan.PlanType,
                x.Amount,
                x.PaymentStatus,
                status = x.ActivatedAt.HasValue ? "Activated" : x.PaymentStatus,
                x.PaymentMethod,
                x.GatewayPaymentId,
                x.TransactionReference,
                x.IsGatewayPaymentVerified,
                x.GatewayMode,
                x.CreatedAt,
                x.PaidAt,
                x.ActivatedAt,
                x.PurchasedDurationMonths,
                x.PurchasedMaxBranches,
                x.PurchasedDailyAppointmentLimit,
                x.PurchasedIncludesCms,
                x.PurchasedIncludesLab,
                x.PurchasedIncludesPharmacy,
                x.GrossNewPlanAmount,
                x.UnusedCreditAmount,
                x.FinalPayableAmount
            }).ToListAsync();
        return Ok(new { page, pageSize, totalCount, items });
    }

    // ============================================================
    // ADMIN - INITIAL CHECKOUT AFTER CLINIC CREATION
    // POST /api/subscriptions/checkout
    // Creates a pending purchase linked to the Admin's existing clinic.
    // Does not activate any subscription or confirm payment.
    // ============================================================
    [Authorize(Roles = "Admin")]
    [HttpPost("checkout")]
    public async Task<IActionResult> Checkout([FromBody] DirectSubscriptionCheckoutDto dto)
    {
        if (dto == null || dto.SubscriptionPlanId <= 0)
            return BadRequest(new { message = "Valid subscription plan is required." });

        var method = NormalizePaymentMethod(dto.PaymentMethod);
        if (method == null)
            return BadRequest(new { message = "Payment method must be UPI, Card, or NetBanking." });

        var adminId = GetCurrentUserId();
        if (adminId <= 0)
            return Unauthorized(new { message = "Invalid Admin token." });

        // Prevent concurrent initial checkouts for the same clinic/Admin.
        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var admin = (await _context.Users
            .FromSqlInterpolated($"SELECT * FROM Users WHERE Id = {adminId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault(x => x.Role == "Admin" && x.IsActive);
        if (admin == null) return Unauthorized();
        if (!admin.EmailVerified)
            return StatusCode(403, new { message = "Verify your email before purchasing a subscription." });
        if (admin.MustChangePassword)
            return StatusCode(403, new { message = "Change your temporary password before subscription checkout." });
        if (!admin.HospitalId.HasValue)
            return Conflict(new { message = "Create your clinic before selecting a subscription.", clinicCreationRequired = true });

        var hospitalId = admin.HospitalId.Value;
        var clinicExists = await LockClinicAsync(hospitalId);
        if (!clinicExists)
            return Conflict(new { message = "The Admin's assigned clinic was not found." });

        // An initial purchase is only valid for a clinic that has never
        // activated a subscription. Expired clinics must use renewal.
        if (await _context.ClinicSubscriptions.AsNoTracking()
            .AnyAsync(x => x.HospitalId == hospitalId))
            return Conflict(new { message = "This clinic already has subscription history. Use renewal or upgrade checkout." });

        if (await _context.SubscriptionPurchases.AnyAsync(x => x.HospitalId == hospitalId && x.ActivatedAt != null))
            return Conflict(new { message = "Existing activated purchase requires subscription history review." });
        var blocked = await CheckUnresolvedAsync(hospitalId, admin.Id);
        if (blocked != null) return blocked;

        var plan = await _context.SubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == dto.SubscriptionPlanId && x.IsActive);
        if (plan == null)
            return NotFound(new { message = "Active subscription plan not found." });
        if (!plan.IsAvailableForPurchase)
            return BadRequest(new { message = "Selected subscription plan is not available for checkout." });

        // Reject new checkout when the saved merchant cannot accept payments.
        // Existing purchases remain recoverable through their original payment APIs.
        if (await GetReadyGatewayModeAsync() == null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Online payment is currently unavailable. Please contact the platform administrator.",
                code = "PAYMENT_GATEWAY_UNAVAILABLE",
                paymentGatewayReady = false
            });

        var purchase = new SubscriptionPurchase
        {
            Name = admin.Name ?? string.Empty,
            Email = admin.Email ?? string.Empty,
            MobileNumber = admin.MobileNumber ?? string.Empty,
            AdminUserId = admin.Id,
            HospitalId = hospitalId,
            AdminCreationStatus = "Created",
            SubscriptionPlanId = plan.Id,
            PurchaseType = "Initial",
            PurchasedDurationMonths = plan.DurationMonths,
            PurchasedIncludesCms = true,
            PurchasedIncludesLab = plan.IncludesLab,
            PurchasedIncludesPharmacy = plan.IncludesPharmacy,
            PurchasedMaxBranches = plan.MaxBranches,
            PurchasedDailyAppointmentLimit = plan.DailyAppointmentLimit,
            Amount = plan.Price,
            GrossNewPlanAmount = plan.Price,
            FinalPayableAmount = plan.Price,
            PaymentMethod = method,
            PaymentStatus = "Pending",
            CreatedAt = DateTime.UtcNow
        };

        _context.SubscriptionPurchases.Add(purchase);
        await _context.SaveChangesAsync();
        QueueSuperAdminSubscriptionNotification(
            "Initial subscription checkout created",
            $"Admin {admin.Email} created Initial purchase #{purchase.Id} for clinic #{hospitalId}, plan {plan.Name}; payment pending.");
        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        return StatusCode(201, new
        {
            message = "Initial subscription purchase created for the clinic. Continue to Cashfree payment.",
            purchaseId = purchase.Id,
            hospitalId,
            clinicId = hospitalId,
            purchaseType = purchase.PurchaseType,
            planId = plan.Id,
            planName = plan.Name,
            planType = plan.PlanType,
            durationMonths = plan.DurationMonths,
            includesCms = purchase.PurchasedIncludesCms,
            includesLab = purchase.PurchasedIncludesLab,
            includesPharmacy = purchase.PurchasedIncludesPharmacy,
            maxBranches = purchase.PurchasedMaxBranches,
            dailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            amount = purchase.Amount,
            currency = "INR",
            paymentMethod = purchase.PaymentMethod,
            paymentStatus = purchase.PaymentStatus,
            paymentGatewayReady = await GetReadyGatewayModeAsync() != null,
            subscriptionActive = false
        });
    }

    public sealed class DirectSubscriptionCheckoutDto
    {
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? MobileNumber { get; set; }
        public int SubscriptionPlanId { get; set; }
        public string? PaymentMethod { get; set; }
    }


    // ============================================================
    // PUBLIC - LIST CMS OWNER PAYMENT METHODS
    // GET /api/subscriptions/payment-methods
    // Merchant readiness is resolved from the same database credential records
    // used by the CMS payment settings workflow, not hard-coded appsettings.
    // This is an availability hint; order creation must independently enforce
    // merchant readiness and verify credentials before contacting Cashfree.
    // ============================================================
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("payment-methods")]
    public async Task<IActionResult> GetPaymentMethods()
    {
        var mode = await GetReadyGatewayModeAsync();
        var configured = mode != null;
        return Ok(new
        {
            gatewayConfigured = configured,
            merchant = "CMS Owner",
            mode = configured ? mode : null,
            paymentMethods = new[]
            {
                new { code = "UPI", name = "UPI", enabled = configured, liveProcessingAvailable = configured && mode == "Live" },
                new { code = "Card", name = "Debit / Credit Card", enabled = configured, liveProcessingAvailable = configured && mode == "Live" },
                new { code = "NetBanking", name = "Net Banking", enabled = configured, liveProcessingAvailable = configured && mode == "Live" }
            }
        });
    }

    // ============================================================
    // PUBLIC - DEVELOPMENT-ONLY DUMMY PAYMENT SUCCESS / FAILURE
    // POST /api/subscriptions/payments/initiate
    // Does not collect money. Failed purchases may be retried.
    // ============================================================
    // Development simulation is restricted to SuperAdmin. Never expose a
    // public endpoint that can mark an arbitrary purchase as Paid.
    [Authorize(Roles = "SuperAdmin")]
    [HttpPost("payments/initiate")]
    public async Task<IActionResult> InitiatePayment(
        [FromBody] InitiateSubscriptionPaymentDto dto)
    {
        if (dto == null || dto.PurchaseId <= 0)
            return BadRequest(new { message = "Valid purchase ID is required." });

        // Never simulate a payment outside Development, including repeat calls.
        if (!_environment.IsDevelopment() || !_configuration.GetValue<bool>("DemoPayments:Enabled") ||
            !IsFinancialEnvironmentAllowed("Test"))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Dummy payments are available only in Development. No money was collected."
            });

        var method = NormalizePaymentMethod(dto.PaymentMethod);
        if (method == null)
            return BadRequest(new { message = "Payment method must be UPI, Card, or NetBanking." });

        var outcome = dto.SimulateResult?.Trim();
        if (!string.Equals(outcome, "Success", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(outcome, "Failed", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "simulateResult must be Success or Failed." });

        // Lock the purchase row until the transaction completes to avoid two
        // concurrent requests both confirming a payment.
        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var purchase = (await _context.SubscriptionPurchases
            .FromSqlInterpolated($"SELECT * FROM SubscriptionPurchases WHERE Id = {dto.PurchaseId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault();

        if (purchase == null)
            return NotFound(new { message = "Subscription purchase not found." });

        if (purchase.CashfreeCredentialId.HasValue || !string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
            purchase.IsGatewayPaymentVerified || purchase.ActivatedAt.HasValue)
            return Conflict(new { message = "A gateway payment attempt cannot be simulated." });

        if (!string.Equals(purchase.PaymentMethod, method, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Payment method does not match checkout selection." });

        if (purchase.PaymentStatus == "Paid")
            return Conflict(new
            {
                purchaseId = purchase.Id,
                paymentStatus = purchase.PaymentStatus,
                paidAt = purchase.PaidAt,
                message = "This purchase is already paid. Another payment cannot be simulated."
            });

        if (purchase.PaymentStatus != "Pending" && purchase.PaymentStatus != "Failed")
            return Conflict(new { message = "Only pending or failed purchases can be simulated." });

        var success = string.Equals(outcome, "Success", StringComparison.OrdinalIgnoreCase);
        var attemptedAt = DateTime.UtcNow;
        var reference = $"SIM-{attemptedAt:yyyyMMddHHmmss}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";

        purchase.PaymentAttemptCount += 1;
        purchase.LastPaymentAttemptAt = attemptedAt;
        purchase.TransactionReference = reference;
        purchase.PaymentFailureReason = success ? null : "Simulated payment failure (Development only).";
        purchase.PaymentStatus = success ? "Paid" : "Failed";
        purchase.PaidAt = success ? attemptedAt : null;
        // A simulated transaction is not a verified external gateway transaction.
        purchase.GatewayPaymentId = null;
        QueueSuperAdminSubscriptionNotification(
            success ? "Subscription Demo Payment Successful" : "Subscription Demo Payment Failed",
            $"Subscription purchase #{purchase.Id} ({purchase.PurchaseType}) for {purchase.Name}: " +
            $"{(success ? "simulated payment succeeded" : "simulated payment failed")}. " +
            $"Amount: ₹{purchase.Amount:F2}. Development simulation only; no real payment collected.");
        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            purchaseId = purchase.Id,
            amount = purchase.Amount,
            currency = "INR",
            paymentMethod = purchase.PaymentMethod,
            paymentStatus = purchase.PaymentStatus,
            paidAt = purchase.PaidAt,
            transactionReference = purchase.TransactionReference,
            paymentFailureReason = purchase.PaymentFailureReason,
            paymentAttemptCount = purchase.PaymentAttemptCount,
            lastPaymentAttemptAt = purchase.LastPaymentAttemptAt,
            simulatedPayment = true,
            realPaymentCollected = false,
            gatewayConfigured = false,
            paymentGatewayReady = false,
            liveProcessingAvailable = false,
            canRetry = !success,
            eligibleForAdminCreation = success && purchase.PurchaseType == "Initial" && purchase.AdminCreationStatus == "Pending",
            message = success
                ? "Dummy payment successful. No real money collected. Awaiting Super Admin account creation."
                : "Dummy payment failed. No real money collected. Retry using the same purchase ID."
        });
    }

    // ============================================================
    // PUBLIC DEVELOPMENT SIMULATION: records Paid or Failed.
    // Simulated Paid is NOT a verified real payment; never expose in production.
    // POST /api/subscriptions/demo/payments/confirm
    // ============================================================
    [AllowAnonymous]
    [HttpPost("demo/payments/confirm")]
    public async Task<IActionResult> ConfirmDemoPayment([FromBody] ConfirmDemoPaymentDto dto)
    {
        if (!DemoPreviewEnabled())
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "Payment simulation is disabled." });

        if (dto == null || dto.PurchaseId <= 0 || string.IsNullOrWhiteSpace(dto.DemoToken))
            return BadRequest(new { message = "Purchase ID and demo token are required." });

        var method = NormalizePaymentMethod(dto.PaymentMethod);
        if (method == null)
            return BadRequest(new { message = "Payment method must be UPI, Card, or NetBanking." });

        var success = string.Equals(dto.SimulateResult?.Trim(), "Success", StringComparison.OrdinalIgnoreCase);
        var failed = string.Equals(dto.SimulateResult?.Trim(), "Failed", StringComparison.OrdinalIgnoreCase);
        if (!success && !failed)
            return BadRequest(new { message = "simulateResult must be Success or Failed." });

        // Restrict client-supplied reasons to a short set of safe demo codes.
        var failureReason = dto.FailureReason?.Trim();
        var permittedReasons = new[] { "SIMULATED_BANK_DECLINED", "SIMULATED_INSUFFICIENT_FUNDS",
            "SIMULATED_TIMEOUT", "SIMULATED_UPI_FAILED", "SIMULATED_NETWORK_ERROR" };
        if (failed && !permittedReasons.Contains(failureReason, StringComparer.OrdinalIgnoreCase))
            failureReason = "SIMULATED_BANK_DECLINED";

        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var purchase = (await _context.SubscriptionPurchases
            .FromSqlInterpolated($"SELECT * FROM SubscriptionPurchases WHERE Id = {dto.PurchaseId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault();

        if (purchase == null || !ValidateDemoToken(purchase, dto.DemoToken))
            return Unauthorized(new { message = "Invalid or expired demo payment token." });

        if (purchase.PurchaseType != "Initial")
            return Conflict(new { message = "Public demo confirmation supports initial checkout only." });
        if (purchase.CashfreeCredentialId.HasValue || !string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
            purchase.IsGatewayPaymentVerified || purchase.ActivatedAt.HasValue)
            return Conflict(new { message = "A gateway payment attempt cannot be simulated." });

        if (!string.Equals(purchase.PaymentMethod, method, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Payment method does not match checkout." });
        if (purchase.PaymentStatus != "Pending" && purchase.PaymentStatus != "Failed")
            return Conflict(new { message = "Purchase is already completed.", paymentStatus = purchase.PaymentStatus });

        var now = DateTime.UtcNow;
        purchase.PaymentAttemptCount++;
        purchase.LastPaymentAttemptAt = now;
        purchase.TransactionReference = $"DEMO-{now:yyyyMMddHHmmss}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";
        purchase.PaymentFailureReason = success ? null : failureReason;
        purchase.PaymentStatus = success ? "Paid" : "Failed";
        // DEVELOPMENT SIMULATION ONLY: PaidAt represents simulated completion, not gateway settlement.
        purchase.PaidAt = success ? now : null;
        purchase.GatewayPaymentId = null;
        QueueSuperAdminSubscriptionNotification(
            success ? "Subscription Demo Payment Successful" : "Subscription Demo Payment Failed",
            $"Initial subscription purchase #{purchase.Id} for {purchase.Name}: " +
            $"{(success ? "simulated payment succeeded" : "simulated payment failed")}. " +
            $"Amount: ₹{purchase.Amount:F2}. Demo only; no real payment collected.");
        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            purchaseId = purchase.Id,
            paymentStatus = purchase.PaymentStatus,
            paymentMethod = purchase.PaymentMethod,
            amount = purchase.Amount,
            transactionReference = purchase.TransactionReference,
            paymentFailureReason = purchase.PaymentFailureReason,
            paymentAttemptCount = purchase.PaymentAttemptCount,
            simulatedPayment = true,
            realPaymentCollected = false,
            eligibleForAdminCreation = success,
            canRetry = !success,
            message = success
                ? "Simulated payment marked Paid. SuperAdmin can now create the Admin. No real money collected."
                : "Demo payment failed. You can try again using the same purchase ID."
        });
    }

    public sealed class ConfirmDemoPaymentDto
    {
        public int PurchaseId { get; set; }
        public string? PaymentMethod { get; set; }
        public string? SimulateResult { get; set; }
        public string? FailureReason { get; set; }
        public string? DemoToken { get; set; }
    }

    // This feature deliberately does not use DemoPayments:Enabled.
    // Development-only simulation; writes Paid/PaidAt for end-to-end testing. Never enable for real customers.
    private bool DemoPreviewEnabled() =>
        _environment.IsDevelopment() && IsFinancialEnvironmentAllowed("Test") &&
        _configuration.GetValue<bool>("DemoPayments:PreviewEnabled") &&
        Encoding.UTF8.GetByteCount(_configuration["DemoPayments:SigningKey"] ?? "") >= 32;

    private string CreateDemoToken(SubscriptionPurchase purchase)
    {
        // Use stable fields. SQL Server can change DateTime tick precision
        // between checkout and the subsequent payment confirmation request.
        var payload = $"CMS-DEMO-V2:{purchase.Id}:{purchase.PaymentMethod}";
        var key = Encoding.UTF8.GetBytes(_configuration["DemoPayments:SigningKey"]!);
        var signature = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(payload));
        return Convert.ToBase64String(signature).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private bool ValidateDemoToken(SubscriptionPurchase purchase, string suppliedToken)
    {
        // CreatedAt is stored in UTC; SQL Server typically reads it back
        // with DateTimeKind.Unspecified, so interpret it explicitly as UTC.
        var createdAtUtc = DateTime.SpecifyKind(purchase.CreatedAt, DateTimeKind.Utc);
        if (createdAtUtc.AddMinutes(30) < DateTime.UtcNow)
            return false;

        var expected = CreateDemoToken(purchase);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var suppliedBytes = Encoding.UTF8.GetBytes(suppliedToken.Trim());
        return CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }

    // ============================================================
    // ADMIN - RENEWAL CHECKOUT (PAYMENT NOT PROCESSED HERE)
    // POST /api/subscriptions/renewals/checkout
    // ============================================================
    [Authorize(Roles = "Admin")]
    [HttpPost("renewals/checkout")]
    public async Task<IActionResult> RenewalCheckout([FromBody] RenewalCheckoutDto dto)
    {
        if (dto == null || dto.SubscriptionPlanId <= 0)
            return BadRequest(new { message = "Valid subscription plan is required." });

        var userId = GetCurrentUserId();
        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var admin = (await _context.Users.FromSqlInterpolated($"SELECT * FROM Users WHERE Id = {userId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault(x => x.Id == userId && x.Role == "Admin" && x.IsActive);
        if (admin == null) return Unauthorized();
        if (!admin.HospitalId.HasValue)
            return Conflict(new { message = "Create your clinic before renewing." });

        var method = NormalizePaymentMethod(dto.PaymentMethod);
        if (method == null)
            return BadRequest(new { message = "Payment method must be UPI, Card, or NetBanking." });

        if (!admin.EmailVerified || admin.MustChangePassword)
            return StatusCode(403, new { message = "Complete account verification before checkout." });
        if (!await LockClinicAsync(admin.HospitalId.Value)) return Conflict(new { message = "Clinic not found." });
        var blocked = await CheckUnresolvedAsync(admin.HospitalId.Value, admin.Id);
        if (blocked != null) return blocked;
        var now = DateTime.UtcNow;
        var plan = await _context.SubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == dto.SubscriptionPlanId && x.IsActive);
        if (plan == null || !plan.IsAvailableForPurchase)
            return BadRequest(new { message = "Valid active paid plan is required." });

        var previous = await _context.ClinicSubscriptions.AsNoTracking().Include(x => x.SubscriptionPlan)
            .Where(x => x.HospitalId == admin.HospitalId && x.SupersededAt == null &&
                x.SupersededBySubscriptionId == null)
            .OrderByDescending(x => x.EndDate).ThenByDescending(x => x.Id).FirstOrDefaultAsync();
        if (previous == null || !plan.CanRenewFrom(previous, now))
            return Conflict(new { message = "Renewal requires an eligible active or expired subscription and compatible plan." });
        var activeBranchCount = await _context.Branches
            .CountAsync(x => x.HospitalId == admin.HospitalId && x.IsActive);
        if (activeBranchCount > plan.MaxBranches)
        {
            return Conflict(new
            {
                message =
                    $"Selected plan allows up to {plan.MaxBranches} active branch(es), " +
                    $"but your clinic currently has {activeBranchCount} active branch(es). Choose a plan with a higher branch limit."
            });
        }

        // Reject new checkout when the saved merchant cannot accept payments.
        // Existing purchases remain recoverable through their original payment APIs.
        if (await GetReadyGatewayModeAsync() == null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Online payment is currently unavailable. Please contact the platform administrator.",
                code = "PAYMENT_GATEWAY_UNAVAILABLE",
                paymentGatewayReady = false
            });

        var purchase = new SubscriptionPurchase
        {
            Name = admin.Name ?? "Clinic Admin",
            Email = (admin.Email ?? string.Empty).Trim().ToLowerInvariant(),
            MobileNumber = admin.MobileNumber ?? string.Empty,
            SubscriptionPlanId = plan.Id,
            PurchaseType = "Renewal",
            PurchasedDurationMonths = plan.DurationMonths,
            PurchasedIncludesCms = true,
            PurchasedIncludesLab = plan.IncludesLab,
            PurchasedIncludesPharmacy = plan.IncludesPharmacy,
            PurchasedMaxBranches = plan.MaxBranches,
            PurchasedDailyAppointmentLimit = plan.DailyAppointmentLimit,
            Amount = plan.Price,
            GrossNewPlanAmount = plan.Price,
            FinalPayableAmount = plan.Price,
            PaymentMethod = method,
            PaymentStatus = "Pending",
            AdminCreationStatus = "Created",
            AdminUserId = admin.Id,
            HospitalId = admin.HospitalId,
            CreatedAt = DateTime.UtcNow
        };
        _context.SubscriptionPurchases.Add(purchase);
        await _context.SaveChangesAsync();
        QueueSuperAdminSubscriptionNotification(
            "Subscription Renewal Checkout Created",
            $"Renewal checkout #{purchase.Id} created for clinic #{purchase.HospitalId}, " +
            $"Admin #{admin.Id}. Plan: {plan.Name}; amount: ₹{purchase.Amount:F2}. " +
            "Payment pending; no money collected.");
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new
        {
            message = "Renewal checkout created. No payment was collected.",
            purchaseId = purchase.Id,
            hospitalId = purchase.HospitalId,
            subscriptionPlanId = plan.Id,
            planName = plan.Name,
            planType = plan.PlanType,
            durationMonths = plan.DurationMonths,
            includesCms = true,
            includesLab = plan.IncludesLab,
            includesPharmacy = plan.IncludesPharmacy,
            maxBranches = purchase.PurchasedMaxBranches,
            dailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            amount = purchase.Amount,
            paymentMethod = purchase.PaymentMethod,
            paymentStatus = purchase.PaymentStatus,
            paymentGatewayReady = await GetReadyGatewayModeAsync() != null
        });
    }

    // ============================================================
    // ADMIN - UPGRADE QUOTE AND CHECKOUT
    // Only Basic -> Super/Premium and Super -> Premium.
    // No payment is collected here. Amounts are computed server-side.
    // ============================================================
    [Authorize(Roles = "Admin")]
    [HttpPost("upgrades/checkout")]
    public async Task<IActionResult> UpgradeCheckout([FromBody] RenewalCheckoutDto dto)
    {
        if (dto == null || dto.SubscriptionPlanId <= 0)
            return BadRequest(new { message = "Valid new subscription plan is required." });

        var userId = GetCurrentUserId();
        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var admin = (await _context.Users.FromSqlInterpolated($"SELECT * FROM Users WHERE Id = {userId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault(x =>
                x.Id == userId && x.Role == "Admin" && x.IsActive);
        if (admin == null) return Unauthorized();
        if (!admin.HospitalId.HasValue) return Conflict(new { message = "Clinic onboarding required." });
        var method = NormalizePaymentMethod(dto.PaymentMethod);
        if (method == null) return BadRequest(new { message = "Invalid payment method." });

        var now = DateTime.UtcNow;
        if (!admin.EmailVerified || admin.MustChangePassword)
            return StatusCode(403, new { message = "Complete account verification before checkout." });
        if (!await LockClinicAsync(admin.HospitalId.Value)) return Conflict(new { message = "Clinic not found." });
        var blocked = await CheckUnresolvedAsync(admin.HospitalId.Value, admin.Id);
        if (blocked != null) return blocked;
        if (await _context.ClinicSubscriptions.AnyAsync(x => x.HospitalId == admin.HospitalId &&
            x.Status == "Active" && x.StartDate > now && x.SupersededAt == null))
            return Conflict(new { message = "A scheduled renewal exists; upgrade requires review." });
        var current = await _context.ClinicSubscriptions
            .Include(x => x.SubscriptionPlan)
            .Where(x => x.HospitalId == admin.HospitalId && x.Status == "Active" &&
                        x.StartDate <= now && x.EndDate > now && x.SupersededAt == null)
            .OrderByDescending(x => x.StartDate).FirstOrDefaultAsync();
        if (current == null) return Conflict(new { message = "An active subscription is required for an upgrade." });
        var plan = await _context.SubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == dto.SubscriptionPlanId && x.IsActive && x.IncludesCms);
        if (plan == null || plan.Price <= 0 || !IsValidDuration(plan.DurationMonths))
            return BadRequest(new { message = "Valid active new plan required." });
        if (!plan.CanUpgradeFrom(current, now))
            return Conflict(new { message = "Upgrade requires a higher tier and preservation of purchased entitlements." });

        // Use elapsed ticks rather than rounded whole days for the unused portion.
        // Current.Amount is the eligible paid amount stored on the active subscription.
        var totalTicks = (current.EndDate - current.StartDate).Ticks;
        var remainingTicks = Math.Max(0L, (current.EndDate - now).Ticks);
        var credit = totalTicks <= 0 ? 0m : decimal.Round(
            current.Amount * remainingTicks / totalTicks, 2, MidpointRounding.AwayFromZero);
        credit = Math.Min(Math.Max(0m, credit), plan.Price);
        var payable = plan.Price - credit;
        if (payable <= 0m) return Conflict(new { message = "Zero-balance upgrades require a separate authorization workflow." });

        // Reject new checkout when the saved merchant cannot accept payments.
        // Existing purchases remain recoverable through their original payment APIs.
        if (await GetReadyGatewayModeAsync() == null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Online payment is currently unavailable. Please contact the platform administrator.",
                code = "PAYMENT_GATEWAY_UNAVAILABLE",
                paymentGatewayReady = false
            });

        var purchase = new SubscriptionPurchase
        {
            Name = admin.Name ?? "Clinic Admin",
            Email = (admin.Email ?? string.Empty).Trim().ToLowerInvariant(),
            MobileNumber = admin.MobileNumber ?? string.Empty,
            SubscriptionPlanId = plan.Id,
            PurchaseType = "Upgrade",
            OriginalSubscriptionId = current.Id,
            OriginalPaidAmount = current.Amount,
            UnusedCreditAmount = credit,
            GrossNewPlanAmount = plan.Price,
            FinalPayableAmount = payable,
            Amount = payable,
            UpgradeMode = "FreshTerm",
            PurchasedDurationMonths = plan.DurationMonths,
            PurchasedIncludesCms = true,
            PurchasedIncludesLab = plan.IncludesLab,
            PurchasedIncludesPharmacy = plan.IncludesPharmacy,
            PurchasedMaxBranches = plan.MaxBranches,
            PurchasedDailyAppointmentLimit = plan.DailyAppointmentLimit,
            PaymentMethod = method,
            PaymentStatus = "Pending",
            AdminCreationStatus = "Created",
            AdminUserId = admin.Id,
            HospitalId = admin.HospitalId,
            CreatedAt = now
        };
        _context.SubscriptionPurchases.Add(purchase);
        await _context.SaveChangesAsync();
        QueueSuperAdminSubscriptionNotification("Subscription Upgrade Checkout Created",
            $"Upgrade checkout #{purchase.Id} for clinic #{purchase.HospitalId}; payable ₹{payable:F2}, credit ₹{credit:F2}. Payment pending.");
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new
        {
            purchaseId = purchase.Id,
            originalSubscriptionId = current.Id,
            newPlanId = plan.Id,
            planType = plan.PlanType,
            durationMonths = plan.DurationMonths,
            grossAmount = plan.Price,
            unusedCredit = credit,
            amount = payable,
            maxBranches = purchase.PurchasedMaxBranches,
            dailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            paymentStatus = "Pending",
            paymentGatewayReady = await GetReadyGatewayModeAsync() != null,
            message = payable == 0m
                ? "Zero-balance upgrade quote created. Requires trusted server-side authorization before activation."
                : "Upgrade checkout created. No payment collected."
        });
    }

    // PAYMENTS - Only independently verified Cashfree purchases can activate.
    // A simulated Paid flag cannot activate a real subscription.
    [Authorize(Roles = "Admin")]
    [HttpPost("upgrades/{purchaseId:int}/activate")]
    public async Task<IActionResult> ActivatePaidUpgrade(int purchaseId)
    {
        var admin = await _context.Users.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == GetCurrentUserId() && x.Role == "Admin" && x.IsActive);
        if (admin == null) return Unauthorized();
        if (!admin.HospitalId.HasValue) return Conflict(new { message = "Clinic onboarding required." });
        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var purchase = (await _context.SubscriptionPurchases
            .FromSqlInterpolated($"SELECT * FROM SubscriptionPurchases WHERE Id = {purchaseId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault(x => x.PurchaseType == "Upgrade" && x.AdminUserId == admin.Id && x.HospitalId == admin.HospitalId);
        if (purchase == null) return NotFound(new { message = "Upgrade purchase not found." });
        if (purchase.ActivatedAt.HasValue)
            return Ok(new { message = "Upgrade already activated.", purchaseId, subscriptionActivated = true, alreadyProcessed = true });
        // PAYMENTS - UPGRADE ACTIVATION SECURITY
        if (!await HasVerifiedCmsGatewayPaymentAsync(purchase))
            return Conflict(new
            {
                message = "Upgrade requires a verified Cashfree payment.",
                purchaseId = purchase.Id,
                paymentStatus = purchase.PaymentStatus,
                isGatewayPaymentVerified = purchase.IsGatewayPaymentVerified
            });
        if (!purchase.OriginalSubscriptionId.HasValue)
            return Conflict(new { message = "Original subscription missing." });
        var current = (await _context.ClinicSubscriptions
            .FromSqlInterpolated($"SELECT * FROM ClinicSubscriptions WHERE Id = {purchase.OriginalSubscriptionId.Value} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault();
        var now = DateTime.UtcNow;
        if (current == null || current.HospitalId != admin.HospitalId || current.Status != "Active" ||
            current.StartDate > now || current.EndDate <= now || current.SupersededAt.HasValue)
            return Conflict(new { message = "Original subscription is no longer current. Requote the upgrade." });
        // Requote when the original term has changed or a concurrent renewal exists.
        if (await _context.ClinicSubscriptions.AnyAsync(x =>
            x.HospitalId == admin.HospitalId && x.Id != current.Id && x.Status == "Active" &&
            x.StartDate <= now && x.EndDate > now && x.SupersededAt == null))
            return Conflict(new { message = "Another active subscription exists. Review subscription history." });
        var replacement = new ClinicSubscription
        {
            HospitalId = current.HospitalId,
            SubscriptionPlanId = purchase.SubscriptionPlanId,
            StartDate = now,
            EndDate = now.AddMonths(purchase.PurchasedDurationMonths),
            Amount = purchase.Amount,
            Status = "Active",
            IncludesCms = purchase.PurchasedIncludesCms,
            IncludesLab = purchase.PurchasedIncludesLab,
            IncludesPharmacy = purchase.PurchasedIncludesPharmacy,
            PurchasedMaxBranches = purchase.PurchasedMaxBranches,
            PurchasedDailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            CreatedByUserId = admin.Id,
            CreatedAt = now
        };
        _context.ClinicSubscriptions.Add(replacement);
        await _context.SaveChangesAsync();
        current.Status = "Superseded";
        current.SupersededAt = now;
        current.SupersededBySubscriptionId = replacement.Id;
        purchase.ActivatedAt = now;
        QueueSuperAdminSubscriptionNotification(
            PaymentModePolicy.GetNotificationTitle("Subscription Upgrade Activated", purchase.GatewayMode),
            PaymentModePolicy.GetNotificationMessage($"Upgrade #{purchase.Id} activated for clinic #{current.HospitalId} after verified Cashfree payment.", purchase.GatewayMode));
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new
        {
            message = "Verified paid upgrade activated successfully.",
            gatewayMode = purchase.GatewayMode,
            isSandbox = purchase.GatewayMode == "Test",
            realPaymentConfirmed = purchase.GatewayMode == "Live",
            purchaseId = purchase.Id,
            subscriptionId = replacement.Id,
            startDate = replacement.StartDate,
            endDate = replacement.EndDate,
            maxBranches = replacement.PurchasedMaxBranches,
            dailyAppointmentLimit = replacement.PurchasedDailyAppointmentLimit
        });
    }

    private static int Tier(string? type) => type?.Trim().ToUpperInvariant() switch
    {
        "BASIC" => 1,
        "SUPER" => 2,
        "PREMIUM" => 3,
        _ => 0
    };

    // ============================================================
    // ADMIN - RENEWAL PURCHASE HISTORY
    // GET /api/subscriptions/renewals/history
    // ============================================================
    [Authorize(Roles = "Admin")]
    [HttpGet("renewals/history")]
    public async Task<IActionResult> RenewalHistory()
    {
        var admin = await _context.Users.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == GetCurrentUserId() && x.Role == "Admin" && x.IsActive);
        if (admin == null) return Unauthorized();
        if (!admin.HospitalId.HasValue)
            return Ok(Array.Empty<object>());

        var history = await _context.SubscriptionPurchases.AsNoTracking()
            .Where(x => x.AdminUserId == admin.Id && x.HospitalId == admin.HospitalId &&
                        x.AdminCreationStatus == "Created" && x.PurchaseType == "Renewal")
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                purchaseId = x.Id,
                x.PurchaseType,
                x.SubscriptionPlanId,
                planName = x.SubscriptionPlan.Name,
                planType = x.SubscriptionPlan.PlanType,
                durationMonths = x.PurchasedDurationMonths,
                x.Amount,
                x.PurchasedMaxBranches,
                x.PurchasedDailyAppointmentLimit,
                x.PaymentMethod,
                x.PaymentStatus,
                status = x.ActivatedAt.HasValue ? "Activated" : x.PaymentStatus,
                x.GatewayPaymentId,
                x.TransactionReference,
                x.IsGatewayPaymentVerified,
                x.GatewayMode,
                x.PaymentFailureReason,
                x.PaymentAttemptCount,
                x.LastPaymentAttemptAt,
                x.CreatedAt,
                x.PaidAt,
                x.ActivatedAt
            })
            .ToListAsync();
        return Ok(history);
    }

    // ============================================================
    // ADMIN - APPLY VERIFIED PAID RENEWAL
    // POST /api/subscriptions/renewals/{purchaseId}/activate
    // The payment must ALREADY be independently verified by the backend.
    // ============================================================
    [Authorize(Roles = "Admin")]
    [HttpPost("renewals/{purchaseId:int}/activate")]
    public async Task<IActionResult> ActivatePaidRenewal(int purchaseId)
    {
        if (purchaseId <= 0) return BadRequest(new { message = "Invalid purchase ID." });
        var userId = GetCurrentUserId();

        // Serializable transaction prevents concurrent activation of the same purchase.
        await using var tx = await _context.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable);

        var admin = await _context.Users.FirstOrDefaultAsync(x =>
            x.Id == userId && x.Role == "Admin" && x.IsActive);
        if (admin == null) return Unauthorized();
        if (!admin.HospitalId.HasValue)
            return Conflict(new { message = "Clinic onboarding is required." });

        // Lock this renewal purchase for the duration of the transaction.
        // Without a row lock, simultaneous activation requests can both read
        // ActivatedAt == null before either one commits.
        var purchase = (await _context.SubscriptionPurchases
            .FromSqlInterpolated($"SELECT * FROM SubscriptionPurchases WHERE Id = {purchaseId} FOR UPDATE")
            .ToListAsync())
            .FirstOrDefault(x => x.AdminUserId == admin.Id &&
                x.HospitalId == admin.HospitalId && x.AdminCreationStatus == "Created" && x.PurchaseType == "Renewal");
        if (purchase == null) return NotFound(new { message = "Renewal purchase not found." });
        await _context.Entry(purchase).Reference(x => x.SubscriptionPlan).LoadAsync();
        if (purchase.PurchaseType != "Renewal")
            return Conflict(new { message = "Initial subscription purchases cannot be activated as renewals." });
        if (purchase.ActivatedAt.HasValue)
            return Ok(new { message = "Renewal already activated.", purchaseId, subscriptionActivated = true, alreadyProcessed = true });
        // PAYMENTS - RENEWAL ACTIVATION SECURITY
        if (!await HasVerifiedCmsGatewayPaymentAsync(purchase))
            return Conflict(new
            {
                message = "Renewal requires a verified Cashfree payment.",
                purchaseId = purchase.Id,
                paymentStatus = purchase.PaymentStatus,
                isGatewayPaymentVerified = purchase.IsGatewayPaymentVerified
            });
        // A purchase used for initial clinic onboarding must never be reactivated as a renewal.
        // Initial purchases are created before the Admin/clinic exists; renewals
        // are created after clinic assignment. ActivatedAt also guards replay.
        var hasOriginalClinicSubscription = await _context.ClinicSubscriptions
            .AnyAsync(x => x.HospitalId == admin.HospitalId);
        if (!hasOriginalClinicSubscription)
            return Conflict(new { message = "Initial clinic subscription must be activated through clinic onboarding." });
        if (purchase.SubscriptionPlan == null ||
            !IsValidDuration(purchase.PurchasedDurationMonths) ||
            !purchase.PurchasedIncludesCms)
            return Conflict(new { message = "Invalid purchased plan or CMS entitlement." });

        if (await _context.Branches.CountAsync(x => x.HospitalId == admin.HospitalId && x.IsActive) > purchase.PurchasedMaxBranches)
            return Conflict(new { message = "Purchased plan cannot accommodate current active branches. Payment retained for review." });
        var now = DateTime.UtcNow;
        var activeSubscriptions = await _context.ClinicSubscriptions
            .Where(x => x.HospitalId == admin.HospitalId && x.Status == "Active" && x.SupersededAt == null)
            .ToListAsync();
        var lastEnd = activeSubscriptions
            .Where(x => x.EndDate > now && x.SupersededAt == null)
            .Select(x => x.EndDate)
            .DefaultIfEmpty(now)
            .Max();

        // Future renewal starts when current paid time ends; otherwise starts now.
        var start = lastEnd > now ? lastEnd : now;
        var end = start.AddMonths(purchase.PurchasedDurationMonths);

        // Keep existing future subscriptions as historical records; they will
        // become effective when their StartDate arrives.
        var renewal = new ClinicSubscription
        {
            HospitalId = admin.HospitalId.Value,
            SubscriptionPlanId = purchase.SubscriptionPlanId,
            StartDate = start,
            EndDate = end,
            Amount = purchase.Amount,
            IncludesCms = purchase.PurchasedIncludesCms,
            IncludesLab = purchase.PurchasedIncludesLab,
            IncludesPharmacy = purchase.PurchasedIncludesPharmacy,
            PurchasedMaxBranches = purchase.PurchasedMaxBranches,
            PurchasedDailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            Status = "Active",
            CreatedByUserId = admin.Id,
            CreatedAt = now
        };
        _context.ClinicSubscriptions.Add(renewal);
        purchase.ActivatedAt = now;
        QueueSuperAdminSubscriptionNotification(
            PaymentModePolicy.GetNotificationTitle("Subscription Renewal Activated", purchase.GatewayMode),
            PaymentModePolicy.GetNotificationMessage($"Subscription renewal purchase #{purchase.Id} activated for clinic #{renewal.HospitalId}. " +
            $"Amount: ₹{renewal.Amount:F2}; coverage: {renewal.StartDate:yyyy-MM-dd} " +
            $"through {renewal.EndDate:yyyy-MM-dd} UTC.", purchase.GatewayMode));
        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            message = "Paid renewal activated successfully.",
            gatewayMode = purchase.GatewayMode,
            isSandbox = purchase.GatewayMode == "Test",
            realPaymentConfirmed = purchase.GatewayMode == "Live",
            purchaseId = purchase.Id,
            subscriptionId = renewal.Id,
            hospitalId = renewal.HospitalId,
            startDate = renewal.StartDate,
            endDate = renewal.EndDate,
            includesCms = renewal.IncludesCms,
            includesLab = renewal.IncludesLab,
            includesPharmacy = renewal.IncludesPharmacy,
            maxBranches = renewal.PurchasedMaxBranches,
            dailyAppointmentLimit = renewal.PurchasedDailyAppointmentLimit,
            status = renewal.StartDate > now ? "Scheduled" : "Active"
        });
    }

    public sealed class RenewalCheckoutDto
    {
        public int SubscriptionPlanId { get; set; }
        public string? PaymentMethod { get; set; }
    }

    private static bool IsValidDuration(int months) =>
        months == 1 || months == 3 || months == 6 || months == 12;

    private int GetCurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    private static string? NormalizePaymentMethod(string? value) =>
        new[] { "UPI", "Card", "NetBanking" }.FirstOrDefault(x =>
            string.Equals(x, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public sealed class InitiateSubscriptionPaymentDto
    {
        public int PurchaseId { get; set; }
        public string? PaymentMethod { get; set; }
        public string? SimulateResult { get; set; }
    }
}
