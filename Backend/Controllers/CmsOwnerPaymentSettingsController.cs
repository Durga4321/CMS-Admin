using System;
using System.Linq;
using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using AuthDemo.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AuthDemo.Controllers;

public class CreateCmsOwnerPaymentSettingsDto
{
    [Required, MaxLength(150)] public string MerchantName { get; set; } = "";
    [Required, RegularExpression("^(Test|Live)$")] public string Mode { get; set; } = "Test";
    [Required, MaxLength(500)] public string AppId { get; set; } = "";
    [Required, MaxLength(1000)] public string SecretKey { get; set; } = "";
    [MaxLength(200)] public string? CredentialReference { get; set; }
}

public class UpdateCmsOwnerPaymentSettingsDto
{
    [Required, MaxLength(150)] public string MerchantName { get; set; } = "";
    [Required, RegularExpression("^(Test|Live)$")] public string Mode { get; set; } = "Test";
    public bool IsEnabled { get; set; }
    [MaxLength(200)] public string? CredentialReference { get; set; }
    [MaxLength(500)] public string? AppId { get; set; }
    [MaxLength(1000)] public string? SecretKey { get; set; }
    public bool SaveCredentialsOnly { get; set; }
    public bool ConfirmLiveMode { get; set; }
}

public class TestCmsCashfreeCredentialsDto
{
    [Required, RegularExpression("^(Test|Live)$")] public string Mode { get; set; } = "Test";
    // Optional legacy diagnostic input. Normal frontend requests omit this.
    [Range(1, int.MaxValue)] public int? CredentialId { get; set; }
    // Optional existing-order diagnostic; not needed for normal verification.
    [MaxLength(100), RegularExpression("^[a-zA-Z0-9_-]+$")]
    public string? OrderId { get; set; }
}

[ApiController]
[Route("api/cms-owner/payment-settings")]
[Authorize(Roles = "SuperAdmin")]
public class CmsOwnerPaymentSettingsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly CashfreeCredentialStore _credentialStore;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHostEnvironment? _environment;

    public CmsOwnerPaymentSettingsController(AppDbContext db, IConfiguration configuration,
        CashfreeCredentialStore credentialStore, IHttpClientFactory httpClientFactory,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _configuration = configuration;
        _credentialStore = credentialStore;
        _httpClientFactory = httpClientFactory;
        _environment = environment;
    }

    private bool IsFinancialEnvironmentAllowed(string mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, _db, mode, _environment);

    private bool IsOwner() => User.IsInRole("SuperAdmin");

    private IQueryable<CashfreeMerchantCredential> Credentials() => _db.CashfreeMerchantCredentials
        .Where(x => x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                    x.MerchantType == CashfreeMerchantCredential.MerchantTypeCms &&
                    x.HospitalId == null);

    private Task<CashfreeMerchantCredential?> Active(string mode, CancellationToken ct) =>
        Credentials().SingleOrDefaultAsync(x => x.Mode == mode && x.IsActive && x.IsVerified && x.RetiredAt == null, ct);

    private Task<CmsOwnerMerchantSetting?> Setting(CancellationToken ct) =>
        _db.CmsOwnerMerchantSettings.SingleOrDefaultAsync(x => x.Id == 1, ct);

    private async Task<object> BuildModeSummaryAsync(string mode, CancellationToken ct)
    {
        var rows = await Credentials().AsNoTracking()
            .Where(x => x.Mode == mode && x.RetiredAt == null)
            .OrderByDescending(x => x.Version).ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        var latest = rows.FirstOrDefault();
        var active = rows.SingleOrDefault(x => x.IsActive && x.IsVerified);
        var hasPendingRotation = active != null && rows.Any(x => x.Version > active.Version);
        var configured = rows.Count > 0;
        var verified = !hasPendingRotation && active != null && active.IsVerified && active.HasStoredCredentials();

        return new
        {
            mode,
            environmentAllowed = IsFinancialEnvironmentAllowed(mode),
            credentialConfigured = configured,
            isVerified = verified,
            isActive = active != null,
            hasPendingRotation,
            activeCredentialId = active?.Id,
            activeVersion = active?.Version,
            activeLastVerifiedAt = active?.LastVerifiedAt,
            latestCredentialId = latest?.Id,
            latestVersion = latest?.Version,
            latestIsVerified = latest?.IsVerified ?? false,
            latestLastVerifiedAt = latest?.LastVerifiedAt,
            latestVerificationMessage = latest?.VerificationMessage,
            maskedAppId = latest != null ? Mask(latest.EncryptedAppId) : string.Empty,
            maskedSecretKey = configured ? "********" : string.Empty
        };
    }

    private object BuildEnvironmentStatus() => new
    {
        environment = _environment?.EnvironmentName ?? (PaymentModePolicy.IsDevelopmentHost() ? "Development" : "Production"),
        allowLiveInDevelopment = PaymentModePolicy.IsLiveAllowedInDevelopment(_configuration, _environment),
        testAllowed = IsFinancialEnvironmentAllowed(PaymentModePolicy.TestMode),
        liveAllowed = IsFinancialEnvironmentAllowed(PaymentModePolicy.LiveMode),
        liveVerificationAllowed = IsFinancialEnvironmentAllowed(PaymentModePolicy.LiveMode)
    };

    private void Audit(string action, string details)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return;
        var now = DateTime.UtcNow;
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = actorId,
            UserName = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "CMS Owner",
            Role = "SuperAdmin",
            Action = action,
            SystemAction = details,
            IsLoginActivity = false,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Browser = Request.Headers.UserAgent.ToString(),
            Timestamp = now,
            LoginTime = now
        });
    }

    private async Task<CashfreeMerchantCredential> Stage(string mode, string appId, string secretKey, CancellationToken ct)
    {
        var version = (await Credentials().Where(x => x.Mode == mode).MaxAsync(x => (int?)x.Version, ct) ?? 0) + 1;
        var now = DateTime.UtcNow;
        var credential = new CashfreeMerchantCredential
        {
            Provider = CashfreeMerchantCredential.ProviderCashfree,
            MerchantType = CashfreeMerchantCredential.MerchantTypeCms,
            HospitalId = null,
            Mode = mode,
            Version = version,
            EncryptedAppId = _credentialStore.EncryptAppId(appId.Trim()),
            EncryptedSecretKey = _credentialStore.EncryptSecretKey(secretKey.Trim()),
            IsActive = false,
            IsVerified = false,
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.CashfreeMerchantCredentials.Add(credential);
        return credential;
    }

    private static void ResetVerification(CmsOwnerMerchantSetting setting)
    {
        setting.IsEnabled = false;
        setting.IsCredentialVerified = false;
        setting.LastCredentialVerifiedAt = null;
        setting.CredentialVerificationMessage = null;
        setting.DeactivatedAt = DateTime.UtcNow;
    }

    private static void ResetKyc(CmsOwnerMerchantSetting setting)
    {
        setting.KycStatus = CmsOwnerMerchantSetting.KycNotStarted;
        setting.ProviderMerchantAccountId = null;
        setting.KycNotes = null;
        setting.KycSubmittedAt = null;
        setting.KycReviewedAt = null;
    }

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!IsOwner()) return Forbid();
        var setting = await Setting(ct);
        var envStatus = BuildEnvironmentStatus();
        var testSummary = await BuildModeSummaryAsync(PaymentModePolicy.TestMode, ct);
        var liveSummary = await BuildModeSummaryAsync(PaymentModePolicy.LiveMode, ct);

        if (setting == null || setting.Provider != "Cashfree")
            return Ok(new
            {
                exists = false,
                provider = "Cashfree",
                merchantName = "CMS Owner",
                mode = "Test",
                isEnabled = false,
                credentialConfigured = false,
                environment = _environment?.EnvironmentName ?? (PaymentModePolicy.IsDevelopmentHost() ? "Development" : "Production"),
                allowLiveInDevelopment = PaymentModePolicy.IsLiveAllowedInDevelopment(_configuration, _environment),
                environmentStatus = envStatus,
                modes = new { test = testSummary, live = liveSummary }
            });

        var credentialConfigured = await Credentials().AnyAsync(
            x => x.Mode == setting.Mode && x.RetiredAt == null, ct);
        var activeRow = await Credentials().AsNoTracking()
            .Where(x => x.Mode == setting.Mode && x.RetiredAt == null)
            .OrderByDescending(x => x.Version).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

        return Ok(new
        {
            exists = true,
            setting.Id,
            setting.Provider,
            setting.MerchantName,
            setting.Mode,
            setting.IsEnabled,
            setting.KycStatus,
            setting.ProviderMerchantAccountId,
            setting.KycSubmittedAt,
            setting.KycReviewedAt,
            setting.CredentialReference,
            credentialConfigured,
            maskedAppId = activeRow != null ? Mask(activeRow.EncryptedAppId) : string.Empty,
            setting.IsCredentialVerified,
            setting.LastCredentialVerifiedAt,
            setting.CredentialVerificationMessage,
            setting.UpdatedAt,
            environment = _environment?.EnvironmentName ?? (PaymentModePolicy.IsDevelopmentHost() ? "Development" : "Production"),
            allowLiveInDevelopment = PaymentModePolicy.IsLiveAllowedInDevelopment(_configuration, _environment),
            environmentStatus = envStatus,
            modes = new { test = testSummary, live = liveSummary }
        });
    }

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("credentials")]
    public async Task<IActionResult> GetCredentials(CancellationToken ct)
    {
        if (!IsOwner()) return Forbid();
        var rows = await Credentials().AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        return Ok(rows.Select(x => new {
            x.Id,
            x.Provider,
            x.Mode,
            x.Version,
            maskedAppId = Mask(x.EncryptedAppId),
            x.IsActive,
            x.IsVerified,
            x.LastVerifiedAt,
            x.VerificationMessage,
            x.CreatedAt,
            x.ActivatedAt,
            x.RetiredAt
        }));
    }

    private string Mask(string encrypted)
    {
        try { return _credentialStore.MaskAppId(_credentialStore.DecryptAppId(encrypted)); }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException) { return "Unavailable"; }
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateCmsOwnerPaymentSettingsDto dto, CancellationToken ct)
    {
        if (!IsOwner()) return Forbid();
        if (!PaymentModePolicy.IsValidMode(dto.Mode))
            return BadRequest(new { message = "Invalid Cashfree merchant mode." });
        if (string.IsNullOrWhiteSpace(dto.MerchantName) || string.IsNullOrWhiteSpace(dto.AppId) || string.IsNullOrWhiteSpace(dto.SecretKey))
            return BadRequest(new { message = "Merchant name, App ID and Secret Key are required." });
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var setting = await Setting(ct);
        if (setting != null && setting.Provider == "Cashfree") return Conflict(new { message = "Merchant exists. Use PUT." });
        var creatingSetting = setting == null;
        if (setting == null)
        {
            // Preserve the singleton ID used by subscription and onboarding services.
            if (await _db.CmsOwnerMerchantSettings.AnyAsync(ct))
                return Conflict(new { message = "Unexpected CMS merchant records exist. Review configuration before creating the central merchant." });
            setting = new CmsOwnerMerchantSetting { Id = 1 };
            _db.CmsOwnerMerchantSettings.Add(setting);
        }
        setting.Provider = "Cashfree";
        setting.MerchantName = dto.MerchantName.Trim();
        setting.Mode = dto.Mode;
        setting.CredentialReference = dto.CredentialReference?.Trim();
        ResetVerification(setting);
        ResetKyc(setting);
        setting.UpdatedAt = DateTime.UtcNow;
        var credential = await Stage(dto.Mode, dto.AppId, dto.SecretKey, ct);
        Audit("CMS Cashfree Merchant Created", $"Mode={dto.Mode}; pending verification");
        if (creatingSetting)
        {
            // The existing SQL Server schema uses an IDENTITY primary key.
            // Keep this session setting scoped to the first insert and the current transaction.
            try
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "SET IDENTITY_INSERT [dbo].[CmsOwnerMerchantSettings] ON;", ct);
                await _db.SaveChangesAsync(ct);
            }
            finally
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "SET IDENTITY_INSERT [dbo].[CmsOwnerMerchantSettings] OFF;", CancellationToken.None);
            }
        }
        else
        {
            await _db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return StatusCode(201, new { message = "Credentials saved. Verify before enabling.", credentialId = credential.Id, setting.Mode, setting.IsEnabled });
    }

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] UpdateCmsOwnerPaymentSettingsDto dto, CancellationToken ct)
    {
        if (!IsOwner()) return Forbid();
        if (!PaymentModePolicy.IsValidMode(dto.Mode))
            return BadRequest(new { message = "Invalid Cashfree merchant mode." });
        if (string.IsNullOrWhiteSpace(dto.MerchantName)) return BadRequest(new { message = "Merchant name is required." });
        var hasAppId = !string.IsNullOrWhiteSpace(dto.AppId);
        var hasSecretKey = !string.IsNullOrWhiteSpace(dto.SecretKey);
        var rotating = hasAppId || hasSecretKey;
        if (rotating && (!hasAppId || !hasSecretKey))
            return BadRequest(new { message = "Supply both App ID and Secret Key." });
        if (dto.SaveCredentialsOnly && !rotating)
            return BadRequest(new { message = "Supply both App ID and Secret Key to save credentials." });
        if (dto.SaveCredentialsOnly && dto.IsEnabled)
            return Conflict(new { message = "Cannot enable merchant while staging credentials only." });
        if (rotating && dto.IsEnabled) return Conflict(new { message = "Stage new keys before enabling." });
        if (!dto.SaveCredentialsOnly && dto.IsEnabled && dto.Mode == PaymentModePolicy.LiveMode && !dto.ConfirmLiveMode)
            return BadRequest(new { message = "Explicit confirmation is required before enabling Live payments." });

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var setting = await Setting(ct);
        if (setting == null || setting.Provider != "Cashfree") return NotFound(new { message = "Cashfree merchant not found. Use POST." });

        if (dto.SaveCredentialsOnly)
        {
            if (setting.IsEnabled && setting.Mode == dto.Mode)
                return Conflict(new { message = "Disable merchant before rotating credentials for the active mode." });

            var staged = await Stage(dto.Mode, dto.AppId!, dto.SecretKey!, ct);
            var stagedNow = DateTime.UtcNow;
            if (setting.Mode == dto.Mode)
            {
                ResetVerification(setting);
                if (dto.Mode == PaymentModePolicy.LiveMode) ResetKyc(setting);
                setting.UpdatedAt = stagedNow;
            }
            Audit("CMS Cashfree Credentials Saved", $"Mode={dto.Mode}; Version={staged.Version}; ActiveModeUnchanged={setting.Mode != dto.Mode}");
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(new { message = $"{dto.Mode} credentials staged for verification.", credentialId = staged.Id, setting.Mode, setting.IsEnabled, credentialMode = dto.Mode });
        }

        if (setting.IsEnabled && (rotating || setting.Mode != dto.Mode))
            return Conflict(new { message = "Disable merchant before rotating or changing mode." });
        var active = await Active(dto.Mode, ct);
        var hasPendingRotation = active != null &&
            await Credentials().AnyAsync(x => x.Mode == dto.Mode &&
                x.RetiredAt == null && x.Version > active.Version, ct);
        if (dto.IsEnabled && !IsFinancialEnvironmentAllowed(dto.Mode))
            return Conflict(new { message = PaymentModePolicy.GetEnvironmentMismatchMessage(_configuration, dto.Mode, _environment) });
        if (dto.IsEnabled && (active == null || !active.HasStoredCredentials() ||
            hasPendingRotation))
            return Conflict(new { message = "Verified active credentials are required." });
        if (rotating && dto.Mode == PaymentModePolicy.LiveMode) ResetKyc(setting);
        var now = DateTime.UtcNow;
        setting.MerchantName = dto.MerchantName.Trim();
        setting.Mode = dto.Mode;
        if (dto.CredentialReference != null) setting.CredentialReference = dto.CredentialReference.Trim();
        CashfreeMerchantCredential? candidate = null;
        if (rotating) candidate = await Stage(dto.Mode, dto.AppId!, dto.SecretKey!, ct);
        setting.IsEnabled = dto.IsEnabled;
        var verified = !rotating && !hasPendingRotation &&
            active != null && active.HasStoredCredentials();
        setting.IsCredentialVerified = verified;
        setting.LastCredentialVerifiedAt = verified ? active?.LastVerifiedAt : null;
        setting.CredentialVerificationMessage = verified ? active?.VerificationMessage : null;
        if (dto.IsEnabled) setting.ActivatedAt = now; else setting.DeactivatedAt = now;
        setting.UpdatedAt = now;
        Audit("CMS Cashfree Merchant Updated", $"Mode={dto.Mode}; Enabled={dto.IsEnabled}; RotationStaged={rotating}");
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { message = rotating ? "New credentials staged for verification." : "Merchant updated.", credentialId = candidate?.Id, setting.Mode, setting.IsEnabled });
    }

    // Automatically select the latest saved credential for the requested mode. In Test mode only,
    // create an unpaid verification order if no existing order ID is supplied.
    // Live mode uses a payment-method eligibility query without creating an order.
    // Explicit order lookup remains available for backward compatibility.
    [HttpPost("test-connection")]
    public async Task<IActionResult> TestConnection([FromBody] TestCmsCashfreeCredentialsDto dto, CancellationToken ct)
    {
        if (!IsOwner()) return Forbid();
        if (!PaymentModePolicy.IsValidMode(dto.Mode))
            return BadRequest(new { message = "Invalid Cashfree merchant mode." });

        var initialSetting = await _db.CmsOwnerMerchantSettings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == 1, ct);
        if (initialSetting == null || initialSetting.Provider != "Cashfree")
            return NotFound(new { message = "Cashfree merchant not found. Save credentials first." });
        if (initialSetting.IsEnabled && initialSetting.Mode == dto.Mode)
            return Conflict(new { message = "Disable merchant before verifying credentials for the active mode." });

        var candidate = await Credentials().AsNoTracking()
            .Where(x => x.Mode == dto.Mode && x.RetiredAt == null)
            .OrderByDescending(x => x.Version).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);
        if (candidate == null) return NotFound(new { message = $"{dto.Mode} credential not found. Save {dto.Mode} credentials first." });
        if (dto.CredentialId.HasValue && dto.CredentialId.Value != candidate.Id)
            return Conflict(new { message = "Verify the latest credential version." });

        var orderReference = dto.OrderId?.Trim();
        var automatic = string.IsNullOrWhiteSpace(orderReference);
        var eligibilityProbe = automatic && dto.Mode == "Live";
        var sandboxOrder = automatic && dto.Mode == "Test";
        // Enforce the financial environment policy (explicit opt-in required for Live in Development).
        if (!IsFinancialEnvironmentAllowed(dto.Mode))
            return Conflict(new { message = PaymentModePolicy.GetEnvironmentMismatchMessage(_configuration, dto.Mode, _environment) });

        if (sandboxOrder)
            orderReference = "cms_verify_" + Guid.NewGuid().ToString("N");

        async Task RecordVerificationFailureAsync(string message)
        {
            var failureNow = DateTime.UtcNow;
            var safeMessage = message.Length > 500 ? message[..500] : message;
            await _db.CashfreeMerchantCredentials
                .Where(x => x.Id == candidate.Id && x.Mode == dto.Mode && !x.IsActive)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.IsVerified, false)
                    .SetProperty(x => x.VerificationMessage, safeMessage), CancellationToken.None);
            Audit("CMS Cashfree Verification Failed", $"Mode={dto.Mode}; Version={candidate.Version}; Reason={safeMessage}");
            await _db.SaveChangesAsync(CancellationToken.None);
        }

        try
        {
            PaymentModePolicy.EnsureModeAllowed(dto.Mode, candidate.Mode);
            var appId = _credentialStore.DecryptAppId(candidate.EncryptedAppId);
            var secretKey = _credentialStore.DecryptSecretKey(candidate.EncryptedSecretKey);
            if (!PaymentModePolicy.AreCredentialKeysCompatibleWithMode(dto.Mode, appId, secretKey, out var keyError))
            {
                await RecordVerificationFailureAsync(keyError);
                return StatusCode(422, new { message = keyError, isVerified = false, mode = dto.Mode });
            }

            var root = PaymentModePolicy.GetGatewayBaseUrl(candidate.Mode);
            using var request = new HttpRequestMessage(automatic ? HttpMethod.Post : HttpMethod.Get,
                new Uri(new Uri(root), eligibilityProbe ? "eligibility/payment_methods" :
                    sandboxOrder ? "orders" : $"orders/{Uri.EscapeDataString(orderReference!)}"));
            request.Headers.Add("x-client-id", appId);
            request.Headers.Add("x-client-secret", secretKey);
            request.Headers.Add("x-api-version", "2023-08-01");
            if (eligibilityProbe)
            {
                // Read-only eligibility query; no customer order or payment is created.
                request.Content = JsonContent.Create(new { queries = new { amount = 1000.00m } });
            }
            else if (sandboxOrder)
            {
                request.Headers.Add("x-idempotency-key", Guid.NewGuid().ToString());
                request.Content = JsonContent.Create(new
                {
                    order_id = orderReference,
                    order_amount = 1.00m,
                    order_currency = "INR",
                    customer_details = new { customer_id = "cms_credential_check", customer_phone = "9999999999" },
                    order_note = "CMS Sandbox credential verification only - do not pay",
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(20).ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture)
                });
            }
            using var client = _httpClientFactory.CreateClient("CashfreePG");
            client.Timeout = TimeSpan.FromSeconds(20);
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                await RecordVerificationFailureAsync($"Cashfree {dto.Mode} verification unsuccessful (HTTP {(int)response.StatusCode}).");
                return StatusCode(422, new { message = "Cashfree verification unsuccessful. Check credentials, mode and gateway access.", gatewayStatus = (int)response.StatusCode, isVerified = false, mode = dto.Mode });
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (eligibilityProbe)
            {
                var methods = document.RootElement;
                // Require recognizable gateway evidence, not merely HTTP 200.
                if (methods.ValueKind != JsonValueKind.Array || !methods.EnumerateArray().Any(item =>
                    item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("entity_type", out var type) && type.ValueKind == JsonValueKind.String &&
                    type.GetString() == "payment_methods" &&
                    item.TryGetProperty("entity_value", out var method) && method.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(method.GetString()) &&
                    item.TryGetProperty("eligibility", out var eligible) && eligible.ValueKind == JsonValueKind.True))
                {
                    await RecordVerificationFailureAsync("Cashfree Live eligibility check did not confirm an eligible payment method.");
                    return StatusCode(422, new { message = "Cashfree did not confirm an eligible payment method. Check merchant access or use an existing order for verification.", isVerified = false, mode = dto.Mode });
                }
            }
            else
            {
                var order = document.RootElement;
                if (order.ValueKind != JsonValueKind.Object ||
                    !order.TryGetProperty("order_id", out var orderId) ||
                    orderId.ValueKind != JsonValueKind.String ||
                    !string.Equals(orderId.GetString(), orderReference, StringComparison.Ordinal))
                {
                    await RecordVerificationFailureAsync("Cashfree order identity could not be verified.");
                    return StatusCode(422, new { message = "Cashfree order identity could not be verified.", isVerified = false, mode = dto.Mode });
                }
                if (sandboxOrder && (!order.TryGetProperty("order_amount", out var amount) ||
                    amount.ValueKind != JsonValueKind.Number || !amount.TryGetDecimal(out var value) || value != 1m ||
                    !order.TryGetProperty("order_currency", out var currency) || currency.ValueKind != JsonValueKind.String || currency.GetString() != "INR" ||
                    !order.TryGetProperty("order_status", out var status) || status.ValueKind != JsonValueKind.String || status.GetString() != "ACTIVE"))
                {
                    await RecordVerificationFailureAsync("Unexpected Cashfree verification order response.");
                    return StatusCode(422, new { message = "Unexpected Cashfree verification order response.", isVerified = false, mode = dto.Mode });
                }
            }
        }
        catch (CryptographicException) { return Conflict(new { message = "Stored credentials could not be decrypted." }); }
        catch (InvalidOperationException) { return Conflict(new { message = "Stored credentials could not be read." }); }
        catch (JsonException) { return StatusCode(502, new { message = "Invalid Cashfree order response." }); }
        catch (FormatException) { return BadRequest(new { message = "Invalid credential format." }); }
        catch (HttpRequestException) { return StatusCode(502, new { message = "Cashfree connection failed." }); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return StatusCode(504, new { message = "Cashfree connection timed out." }); }

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var setting = await Setting(ct);
        var current = await Credentials().SingleOrDefaultAsync(x => x.Id == candidate.Id && x.Mode == dto.Mode && x.RetiredAt == null, ct);
        if (setting == null || setting.Provider != "Cashfree" || (setting.IsEnabled && setting.Mode == dto.Mode) ||
            current == null || current.UpdatedAt != candidate.UpdatedAt ||
            current.Version != candidate.Version ||
            current.EncryptedAppId != candidate.EncryptedAppId ||
            current.EncryptedSecretKey != candidate.EncryptedSecretKey)
            return Conflict(new { message = "Merchant state or credentials changed during verification." });
        var latest = await Credentials().Where(x => x.Mode == dto.Mode).MaxAsync(x => x.Version, ct);
        if (current.Version != latest) return Conflict(new { message = "Verify the latest credential version." });
        var now = DateTime.UtcNow;
        var old = await Credentials().Where(x => x.Mode == dto.Mode && x.Id != current.Id && x.RetiredAt == null).ToListAsync(ct);
        foreach (var row in old) { row.IsActive = false; row.RetiredAt = now; row.UpdatedAt = now; }
        await _db.SaveChangesAsync(ct);
        var wasActive = current.IsActive;
        current.IsActive = true; current.IsVerified = true; current.LastVerifiedAt = now;
        current.VerificationMessage = eligibilityProbe ? "Cashfree Live payment-method eligibility query succeeded." :
            sandboxOrder ? "Cashfree Sandbox verification order created successfully." : "Cashfree order lookup succeeded.";
        current.ActivatedAt = now; current.UpdatedAt = now;
        if (setting.Mode == dto.Mode)
        {
            if (!wasActive && dto.Mode == "Live") ResetKyc(setting);
            setting.IsCredentialVerified = true; setting.LastCredentialVerifiedAt = now;
            setting.CredentialVerificationMessage = current.VerificationMessage; setting.UpdatedAt = now;
        }
        Audit("CMS Cashfree Credentials Verified", $"Mode={dto.Mode}; Version={current.Version}");
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { message = $"{dto.Mode} Cashfree credentials verified.", credentialId = current.Id, isVerified = true, mode = dto.Mode, verificationMessage = current.VerificationMessage });
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        if (!IsOwner()) return Forbid();
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var setting = await Setting(ct);
        if (setting == null || setting.Provider != "Cashfree") return NotFound();
        var rows = await Credentials().Where(x => x.RetiredAt == null).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var row in rows) { row.IsActive = false; row.RetiredAt = now; row.UpdatedAt = now; }
        ResetVerification(setting); ResetKyc(setting); setting.UpdatedAt = now;
        Audit("CMS Cashfree Merchant Retired", $"CredentialsRetired={rows.Count}");
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { message = "Merchant disabled and credentials retired.", retiredCredentials = rows.Count, historicalRecordsPreserved = true });
    }
}
