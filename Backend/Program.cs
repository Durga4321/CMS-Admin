using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using System.IO;

using Microsoft.EntityFrameworkCore;
using AuthDemo.Data;
using AuthDemo.Helpers;
using AuthDemo.Models;
using AuthDemo.Services;
using AuthDemo.Services.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using System.Text;
using Pomelo.EntityFrameworkCore.MySql.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// ======================================================
// PAYMENTS - PERSISTENT DATA PROTECTION KEY RING
// ======================================================
// Keep this key ring secure and backed up. Windows uses DPAPI; Linux
// deployments persist the key ring in a private Docker volume.
// Preserve the existing Data Protection application name discriminator so
// already-encrypted Cashfree merchant credentials remain readable.
var dataProtectionFolder = OperatingSystem.IsWindows()
    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Adminclinic", "DataProtectionKeys")
    : Environment.GetEnvironmentVariable("DATA_PROTECTION_KEYS_PATH") ?? "/var/lib/adminclinic/dataprotection";

Directory.CreateDirectory(dataProtectionFolder);

var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("Adminclinic-Razorpay")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionFolder));

if (OperatingSystem.IsWindows())
{
    dataProtection.ProtectKeysWithDpapi();
}

builder.Services.AddScoped<CashfreeCredentialStore>();
builder.Services.AddScoped<CashfreeCredentialStoreService>();

// ======================================================
// 1. DATABASE CONFIGURATION
// ======================================================

var defaultConnectionString =
    builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseMySql(
        defaultConnectionString,
        EF.IsDesignTime
            ? new MySqlServerVersion(new Version(8, 0, 36))
            : ServerVersion.AutoDetect(defaultConnectionString),
        mySqlOptions => mySqlOptions.SchemaBehavior(MySqlSchemaBehavior.Ignore)
    )
);

// ======================================================
// 2. REGISTER SERVICES
// ======================================================

builder.Services.AddScoped<EmailHelper>();
builder.Services.AddScoped<JwtHelper>();

builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IStaffService, StaffService>();
builder.Services.AddScoped<IAppointmentService, AppointmentService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<PharmacyOtcSalesService>();

builder.Services.AddScoped<NotificationService>();
builder.Services.AddHostedService<
    AuthDemo.Services.CmsWebhookRetryBackgroundService>();

// PAYMENTS - Shared HTTP client factory for location lookups and Cashfree.
// Register once; all services use the same factory.
builder.Services.AddHttpClient();
builder.Services.AddHttpClient("CashfreePG", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});
// ======================================================
// 3. CONTROLLERS
// ======================================================

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.SuppressModelStateInvalidFilter = false;
    });

builder.Services.AddEndpointsApiExplorer();

// ======================================================
// PAYMENTS - CASHFREE GATEWAY & HOSPITAL BILLING SERVICES
// ======================================================

builder.Services.AddScoped<PaymentMerchantRouter>();
builder.Services.AddScoped<HospitalCashfreeGatewayService>();
builder.Services.AddScoped<CashfreeSettlementGatewayService>();
builder.Services.AddScoped<ICashfreeSettlementSummaryProvider>(sp =>
    sp.GetRequiredService<CashfreeSettlementGatewayService>());
builder.Services.AddScoped<ICashfreeSettlementEvidenceProvider>(sp =>
    sp.GetRequiredService<CashfreeSettlementGatewayService>());

// Hospital Cashfree order, link, allocation, webhook, refund, dispute & chargeback services.
builder.Services.AddScoped<HospitalPaymentOrderService>();
builder.Services.AddScoped<HospitalPaymentAllocationService>();
builder.Services.AddScoped<HospitalPaymentLinkService>();
builder.Services.AddScoped<HospitalPaymentWebhookService>();
builder.Services.AddScoped<HospitalPaymentRefundService>();
builder.Services.AddScoped<HospitalRefundReconciliationService>();
builder.Services.AddScoped<HospitalPaymentDisputeActionService>();
builder.Services.AddScoped<HospitalPaymentDisputeService>();
builder.Services.AddScoped<HospitalChargebackAdjustmentService>();
builder.Services.AddScoped<HospitalChargebackReconciliationService>();

// Hospital settlement & payment recovery reconciliation.
builder.Services.AddScoped<HospitalSettlementReconciliationLockService>();
builder.Services.AddScoped<HospitalSettlementReconciliationService>();
builder.Services.AddHostedService<HospitalSettlementReconciliationBackgroundService>();
builder.Services.AddHostedService<CashfreeSettlementSyncBackgroundService>();
builder.Services.AddScoped<HospitalPaymentRecoveryService>();
builder.Services.AddScoped<HospitalPaymentRecoveryLockService>();
builder.Services.AddHostedService<HospitalReconciliationDiscoveryWorker>();
builder.Services.AddScoped<HospitalPaymentRecoveryExecutor>();

// =====================================================
// PAYMENTS - CMS OWNER CASHFREE SUBSCRIPTION SERVICES
// =====================================================

builder.Services.AddScoped<CmsSubscriptionCashfreeService>();
builder.Services.AddScoped<CmsCashfreeWebhookVerifier>();
builder.Services.AddScoped<CmsSubscriptionWebhookProcessor>();
builder.Services.AddScoped<CmsCashfreePaymentReconciliationService>();
builder.Services.AddScoped<CmsCashfreeReconciliationService>();
builder.Services.AddScoped<CmsSettlementReconciliationService>();
builder.Services.AddScoped<CmsSubscriptionDisputeService>();

// ======================================================
// 4. CORS CONFIGURATION
// ======================================================

const string CorsPolicyName = "PulseleefCorsPolicy";

var originSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

void AddValidOrigins(IEnumerable<string?>? candidates)
{
    if (candidates == null) return;
    foreach (var candidate in candidates)
    {
        var trimmed = candidate?.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Contains('*'))
            continue;
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https")
        {
            originSet.Add($"{uri.Scheme}://{uri.Authority}");
        }
    }
}

AddValidOrigins(
    builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>());

var scalarAllowedOrigins = builder.Configuration["Cors:AllowedOrigins"];
if (!string.IsNullOrWhiteSpace(scalarAllowedOrigins))
{
    AddValidOrigins(scalarAllowedOrigins.Split(
        new[] { ',', ';' },
        StringSplitOptions.RemoveEmptyEntries));
}

if (!builder.Environment.IsDevelopment())
{
    var configuredDomain = (
        Environment.GetEnvironmentVariable("DOMAIN") ??
        builder.Configuration["Domain"] ??
        builder.Configuration["DOMAIN"] ??
        "pulseleef.com")
        .Trim()
        .TrimEnd('/');

    if (!string.IsNullOrWhiteSpace(configuredDomain) &&
        !configuredDomain.Contains('*') &&
        !configuredDomain.Contains('/'))
    {
        var bareDomain = configuredDomain.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? configuredDomain[4..]
            : configuredDomain;
        AddValidOrigins(new[]
        {
            $"https://{bareDomain}",
            $"https://www.{bareDomain}"
        });
    }
}

var allowedOrigins = originSet.ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicyName, policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
        // Authentication uses Bearer JWT tokens in Authorization headers,
        // so cross-origin cookie credentials are not enabled.
    });
});

// ======================================================
// 5. SWAGGER CONFIGURATION
// ======================================================

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "Clinic API",
        Version = "v1"
    });

    options.AddSecurityDefinition(
        "Bearer",
        new Microsoft.OpenApi.Models.OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = Microsoft.OpenApi.Models.ParameterLocation.Header,
            Description = "Enter JWT Token"
        }
    );

    options.AddSecurityRequirement(
        new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
        {
            {
                new Microsoft.OpenApi.Models.OpenApiSecurityScheme
                {
                    Reference =
                        new Microsoft.OpenApi.Models.OpenApiReference
                        {
                            Type =
                                Microsoft.OpenApi.Models.ReferenceType
                                    .SecurityScheme,
                            Id = "Bearer"
                        }
                },
                Array.Empty<string>()
            }
        }
    );
});

// ======================================================
// 6. JWT AUTHENTICATION
// ======================================================

var jwtKey = builder.Configuration["Jwt:Key"];

if (!EF.IsDesignTime &&
    (string.IsNullOrWhiteSpace(jwtKey) ||
     Encoding.UTF8.GetByteCount(jwtKey) < 32))
{
    throw new InvalidOperationException(
        "Jwt:Key must contain at least 32 UTF-8 bytes."
    );
}

var effectiveJwtKey = !string.IsNullOrWhiteSpace(jwtKey)
    ? jwtKey
    : new string('0', 32);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters =
            new TokenValidationParameters
            {
                ValidateIssuer = false,
                ValidateAudience = false,

                ValidateIssuerSigningKey = true,

                IssuerSigningKey =
                    new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes(effectiveJwtKey)
                    ),

                ValidateLifetime = true,

                ClockSkew = TimeSpan.Zero
            };
    });

builder.Services.AddAuthorization();

// ======================================================
// 7. RATE LIMITING FOR DEMO PAYMENT
// ======================================================

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode =
        StatusCodes.Status429TooManyRequests;

    options.AddPolicy("admin-registration", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("patient-registration", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddFixedWindowLimiter(
        "demo-payment",
        limiter =>
        {
            limiter.PermitLimit = 10;

            limiter.Window =
                TimeSpan.FromMinutes(1);

            limiter.QueueLimit = 0;

            limiter.AutoReplenishment = true;
        }
    );
});

// ======================================================
// 8. VALIDATE DEMO PAYMENT CONFIGURATION
// ======================================================

var demoPaymentsEnabled =
    builder.Configuration.GetValue<bool>(
        "DemoPayments:Enabled"
    );

if (demoPaymentsEnabled)
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "Demo payments can only be enabled in Development."
        );
    }

    var connectionString =
        builder.Configuration.GetConnectionString(
            "DefaultConnection"
        );

    var sqlConnectionBuilder =
        new MySqlConnector.MySqlConnectionStringBuilder(
            connectionString
        );

    var databaseName =
        sqlConnectionBuilder.Database;

    if (string.IsNullOrWhiteSpace(databaseName) ||
        !databaseName.StartsWith(
            "CMS_DEMO_",
            StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            "Demo payments require a separate MySQL " +
            "database whose name starts with CMS_DEMO_."
        );
    }

    var demoSigningKey =
        builder.Configuration["DemoPayments:SigningKey"];

    if (string.IsNullOrWhiteSpace(demoSigningKey) ||
        Encoding.UTF8.GetByteCount(demoSigningKey) < 32)
    {
        throw new InvalidOperationException(
            "DemoPayments:SigningKey must contain " +
            "at least 32 UTF-8 bytes."
        );
    }
}

// ======================================================
// 8A. VALIDATE PREVIEW-ONLY DEMO PAYMENTS
// ======================================================
// PreviewEnabled enables public frontend simulation in the existing CMSDB.
// In Development only, success writes Paid and failure writes Failed.
// THIS DOES NOT COLLECT OR VERIFY REAL MONEY. Disable before production.
// No manual SuperAdmin payment approval is required.
var demoPreviewEnabled = builder.Configuration.GetValue<bool>(
    "DemoPayments:PreviewEnabled");

if (demoPreviewEnabled)
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "DemoPayments:PreviewEnabled is allowed only in Development.");
    }

    if (demoPaymentsEnabled)
    {
        throw new InvalidOperationException(
            "Enable either DemoPayments:PreviewEnabled or DemoPayments:Enabled, not both.");
    }

    var previewSigningKey = builder.Configuration["DemoPayments:SigningKey"];
    if (string.IsNullOrWhiteSpace(previewSigningKey) ||
        Encoding.UTF8.GetByteCount(previewSigningKey) < 32)
    {
        throw new InvalidOperationException(
            "DemoPayments:SigningKey must contain at least 32 UTF-8 bytes when preview mode is enabled.");
    }
}

// ======================================================
// 9. BUILD APPLICATION
// ======================================================

var app = builder.Build();

// ======================================================
// 10. DATABASE + SUPER ADMIN SEED
// ======================================================

using (var scope = app.Services.CreateScope())
{
    var context =
        scope.ServiceProvider.GetRequiredService<AppDbContext>();

    // Ensure MySQL converted databases have all Cashfree tables/columns/indexes,
    // then apply any remaining pending EF Core migrations safely.
    await MySqlSchemaSync.EnsureCashfreeSchemaAsync(
        context,
        app.Logger,
        app.Lifetime.ApplicationStopping);

    var pendingMigrations = await context.Database.GetPendingMigrationsAsync(
        app.Lifetime.ApplicationStopping);
    if (pendingMigrations.Any())
    {
        await context.Database.MigrateAsync(app.Lifetime.ApplicationStopping);
    }

    var superAdmin = await context.Users
        .FirstOrDefaultAsync(
            x => x.Role == "SuperAdmin"
        );

    // Development only. Configure BootstrapSuperAdmin:Email and
    // BootstrapSuperAdmin:Password using User Secrets or environment variables.
    // Existing SuperAdmin credentials are never overwritten.

    var bootstrapEmail = builder.Configuration["BootstrapSuperAdmin:Email"];
    var bootstrapPassword = builder.Configuration["BootstrapSuperAdmin:Password"];

    if (superAdmin == null &&
        app.Environment.IsDevelopment() &&
        !string.IsNullOrWhiteSpace(bootstrapEmail) &&
        !string.IsNullOrWhiteSpace(bootstrapPassword))
    {
        context.Users.Add(new User
        {
            Name = "Super Admin",

            MobileNumber = "0000000000",

            Email = bootstrapEmail.Trim(),

            PasswordHash =
                BCrypt.Net.BCrypt.HashPassword(bootstrapPassword),

            Role = "SuperAdmin",

            HospitalId = null,

            IsActive = true,

            // Fixed SuperAdmin credentials are not subject to first-login rotation.
            MustChangePassword = false
        });

        await context.SaveChangesAsync();
    }
}

// ======================================================
// 11. SWAGGER MIDDLEWARE
// ======================================================

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();

    app.UseSwaggerUI();
}

// ======================================================
// 12. COMMON MIDDLEWARE
// ======================================================

// TLS is terminated by the public reverse proxy in Docker deployments.
if (string.Equals(Environment.GetEnvironmentVariable("BEHIND_PROXY"), "true", StringComparison.OrdinalIgnoreCase))
{
    var forwardedHeadersOptions = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    };
    forwardedHeadersOptions.KnownNetworks.Clear();
    forwardedHeadersOptions.KnownProxies.Clear();
    app.UseForwardedHeaders(forwardedHeadersOptions);
}
else
{
    app.UseHttpsRedirection();
}

app.UseStaticFiles();

app.UseRouting();

app.UseCors(CorsPolicyName);

app.UseRateLimiter();

app.UseAuthentication();

// ======================================================
// 13. FIRST-LOGIN PASSWORD CHANGE ENFORCEMENT
// ======================================================
// Check the database on each authenticated API request, rather than
// trusting a potentially stale MustChangePassword JWT claim.
// This runs before subscription enforcement and authorization.
app.Use(async (httpContext, next) =>
{
    var path = httpContext.Request.Path;

    if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
        httpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null ||
        httpContext.User.Identity?.IsAuthenticated != true)
    {
        await next();
        return;
    }

    // Password changes and logout must remain possible while restricted.
    // Login, OTP and reset endpoints are already marked [AllowAnonymous].
    var isPasswordChange =
        path.Equals("/api/Auth/change-password", StringComparison.OrdinalIgnoreCase) &&
        HttpMethods.IsPost(httpContext.Request.Method);
    var isLogout =
        path.Equals("/api/Auth/logout", StringComparison.OrdinalIgnoreCase) &&
        HttpMethods.IsPost(httpContext.Request.Method);

    if (!int.TryParse(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var currentUserId))
    {
        httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await httpContext.Response.WriteAsJsonAsync(new { message = "Invalid user identity." });
        return;
    }

    var db = httpContext.RequestServices.GetRequiredService<AppDbContext>();
    var account = await db.Users.AsNoTracking()
        .Where(x => x.Id == currentUserId)
        .Select(x => new
        {
            x.IsActive,
            x.MustChangePassword,
            Role = x.Role ?? string.Empty,
            x.HospitalId,
            x.BranchId,
            x.EmailVerified
        })
        .FirstOrDefaultAsync();

    if (account == null || !account.IsActive)
    {
        httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await httpContext.Response.WriteAsJsonAsync(new
        {
            message = "User account is inactive or unavailable."
        });
        return;
    }

    httpContext.Items["__VerifiedUserTuple"] = ValueTuple.Create(
        account.Role,
        account.IsActive,
        account.HospitalId,
        account.BranchId,
        account.EmailVerified,
        account.MustChangePassword);

    // SuperAdmin retains the configured fixed password; other users must
    // complete their first-login password change before accessing APIs.
    if (account.MustChangePassword &&
        !httpContext.User.IsInRole("SuperAdmin") &&
        !isPasswordChange &&
        !isLogout)
    {
        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        await httpContext.Response.WriteAsJsonAsync(new
        {
            message = "You must change your temporary password before continuing.",
            mustChangePassword = true,
            forcePasswordChange = true
        });
        return;
    }

    await next();
});

// ======================================================
// 13. CLINIC ONBOARDING AND SUBSCRIPTION ENFORCEMENT
// ======================================================
// Onboarding APIs remain available before the first subscription is active.
// Operational APIs require a currently active subscription.
// Controllers must still authorize ownership of clinic and purchase records.
app.Use(async (httpContext, next) =>
{
    var path = httpContext.Request.Path;
    var method = httpContext.Request.Method;

    if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
        httpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null ||
        httpContext.User.Identity?.IsAuthenticated != true ||
        httpContext.User.IsInRole("SuperAdmin"))
    {
        await next();
        return;
    }

    if (!int.TryParse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
    {
        httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await httpContext.Response.WriteAsJsonAsync(new { message = "Invalid user identity." });
        return;
    }

    var db = httpContext.RequestServices.GetRequiredService<AppDbContext>();
    var account = httpContext.Items["__VerifiedUserTuple"] is ValueTuple<string, bool, int?, int?, bool, bool> cachedUser
        ? new
        {
            Id = userId,
            Role = cachedUser.Item1,
            IsActive = cachedUser.Item2,
            HospitalId = cachedUser.Item3,
            BranchId = cachedUser.Item4,
            EmailVerified = cachedUser.Item5,
            MustChangePassword = cachedUser.Item6
        }
        : await db.Users.AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => new { x.Id, Role = x.Role ?? string.Empty, x.IsActive, x.HospitalId, x.BranchId, x.EmailVerified, x.MustChangePassword })
            .FirstOrDefaultAsync();

    if (account == null || !account.IsActive)
    {
        httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await httpContext.Response.WriteAsJsonAsync(new { message = "User account is inactive or unavailable." });
        return;
    }

    // Patient checkout must use the current authenticated Patient account.
    // Keep all existing hospital and active-subscription checks below.
    if (path.StartsWithSegments("/api/patient/appointments", StringComparison.OrdinalIgnoreCase) &&
        (httpContext.User.IsInRole("Patient") || account.Role == "Patient"))
    {
        if (!httpContext.User.IsInRole("Patient") || account.Role != "Patient")
        {
            httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
            await httpContext.Response.WriteAsJsonAsync(new { message = "Patient account role changed. Sign in again." });
            return;
        }
    }

    // Authentication, password change and token refresh are handled by their
    // own controllers. They must remain reachable during onboarding.
    if (path.StartsWithSegments("/api/Auth", StringComparison.OrdinalIgnoreCase))
    {
        await next();
        return;
    }

    // Keep all SuperAdmin management endpoints under their own role policies.
    // A non-SuperAdmin must never bypass subscription checks via this prefix.
    if (path.StartsWithSegments("/api/superadmin", StringComparison.OrdinalIgnoreCase))
    {
        await next();
        return;
    }

    // Permit only specific onboarding and subscription-management routes.
    // These exemptions do not bypass controller authorization or payment checks.
    var routePath = (path.Value ?? string.Empty).TrimEnd('/');
    bool IsRoute(string value) => string.Equals(routePath, value, StringComparison.OrdinalIgnoreCase);
    bool IsPurchaseRoute(string pattern) => System.Text.RegularExpressions.Regex.IsMatch(
        routePath, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase |
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    var isAdmin = account.Role == "Admin" && httpContext.User.IsInRole("Admin");
    var adminOnboarding = isAdmin &&
        account.EmailVerified && !account.MustChangePassword &&
        (
            (HttpMethods.IsPost(method) && !account.HospitalId.HasValue &&
             (IsRoute("/api/clinics") || IsRoute("/api/admin/onboarding/clinic"))) ||
            (HttpMethods.IsGet(method) && path.StartsWithSegments("/api/Location", StringComparison.OrdinalIgnoreCase)) ||
            (HttpMethods.IsGet(method) &&
             (IsRoute("/api/subscriptions/public/plans") ||
              IsRoute("/api/subscriptions/payment-methods") ||
              IsRoute("/api/subscriptions/my") ||
              IsRoute("/api/subscriptions/history") ||
              IsRoute("/api/subscriptions/renewals/history") ||
              IsPurchaseRoute(@"\A/api/cms/subscription-payments/[0-9]+/status\z"))) ||
            (HttpMethods.IsPost(method) &&
             (IsRoute("/api/subscriptions/checkout") ||
              IsRoute("/api/subscriptions/renewals/checkout") ||
              IsRoute("/api/subscriptions/upgrades/checkout") ||
              IsRoute("/api/cms/subscription-payments/verify") ||
              IsPurchaseRoute(@"\A/api/subscriptions/(renewals|upgrades)/[0-9]+/activate\z") ||
              IsPurchaseRoute(@"\A/api/cms/subscription-payments/create-order/[0-9]+\z") ||
              IsPurchaseRoute(@"\A/api/cms/subscription-payments/[0-9]+/resume\z")))
        );

    if (adminOnboarding)
    {
        await next();
        return;
    }

    if (!account.HospitalId.HasValue)
    {
        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        await httpContext.Response.WriteAsJsonAsync(new
        {
            message = "Create your clinic before accessing operational APIs.",
            onboardingRequired = account.Role == "Admin"
        });
        return;
    }

    // A newly created clinic can be linked in the database before an older JWT
    // contains HospitalId. Only onboarding paths above bypass this check.
    if (!int.TryParse(httpContext.User.FindFirstValue("HospitalId"), out var tokenHospitalId) ||
        tokenHospitalId != account.HospitalId.Value)
    {
        httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await httpContext.Response.WriteAsJsonAsync(new
        {
            message = "Clinic assignment changed. Refresh your login token.",
            refreshTokenRequired = true
        });
        return;
    }

    // The Admin shell needs its own permission metadata during checkout.
    // Require a current clinic claim (checked above); this does not grant
    // access to any operational endpoint or permission mutation.
    if (isAdmin && account.EmailVerified && !account.MustChangePassword &&
        HttpMethods.IsGet(method) && IsRoute("/api/user-permissions/me"))
    {
        await next();
        return;
    }

    var now = DateTime.UtcNow;
    var subscription = await db.ClinicSubscriptions.AsNoTracking()
        .Where(x => x.HospitalId == account.HospitalId.Value &&
                    x.Status == "Active" && x.StartDate <= now && x.EndDate > now &&
                    x.SupersededAt == null && x.SupersededBySubscriptionId == null)
        .OrderByDescending(x => x.StartDate)
        .ThenByDescending(x => x.Id)
        .Select(x => new { x.IncludesCms, x.IncludesLab, x.IncludesPharmacy })
        .FirstOrDefaultAsync();

    if (subscription == null)
    {
        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        await httpContext.Response.WriteAsJsonAsync(new
        {
            message = "Activate or renew the clinic subscription to access operational APIs.",
            subscriptionRequired = true
        });
        return;
    }

    if (!subscription.IncludesCms)
    {
        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        await httpContext.Response.WriteAsJsonAsync(new { message = "CMS module is not included in this subscription." });
        return;
    }

    httpContext.Items["__VerifiedSubIncludesLab"] = subscription.IncludesLab;

    // Explicit prefixes here are a defense-in-depth check, not a complete
    // module inventory. Apply authorization policies to every Lab/Pharmacy
    // controller, including endpoints outside these route prefixes.
    if (path.StartsWithSegments("/api/Lab", StringComparison.OrdinalIgnoreCase) && !subscription.IncludesLab)
    {
        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        await httpContext.Response.WriteAsJsonAsync(new { message = "Lab module is not included in this subscription." });
        return;
    }

    if (path.StartsWithSegments("/api/Pharmacy", StringComparison.OrdinalIgnoreCase) && !subscription.IncludesPharmacy)
    {
        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        await httpContext.Response.WriteAsJsonAsync(new { message = "Pharmacy module is not included in this subscription." });
        return;
    }

    await next();
});

// ======================================================
// 22. AUTHORIZATION
// ======================================================

app.UseAuthorization();

// ======================================================
// 23. MAP CONTROLLERS
// ======================================================

app.MapControllers();

// ======================================================
// 24. RUN APPLICATION
// ======================================================

app.Run();

