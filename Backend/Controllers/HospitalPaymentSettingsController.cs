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

public class CreateHospitalPaymentSettingsDto
{
    [Required, MaxLength(150)] public string MerchantName { get; set; } = "";
    [Required, RegularExpression("^(Test|Live)$")] public string Mode { get; set; } = "Test";
    [Required, MaxLength(500)] public string AppId { get; set; } = "";
    [Required, MaxLength(1000)] public string SecretKey { get; set; } = "";
    [MaxLength(200)] public string? CredentialReference { get; set; }
}

public class UpdateHospitalPaymentSettingsDto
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

public class TestHospitalCashfreeCredentialsDto
{
    [Required, RegularExpression("^(Test|Live)$")] public string Mode { get; set; } = "Test";
    [Range(1, int.MaxValue)] public int? CredentialId { get; set; }
    [MaxLength(100), RegularExpression("^[a-zA-Z0-9_-]+$")]
    public string? OrderId { get; set; }
}

[ApiController]
[Route("api/hospital/payment-settings")]
[Authorize(Roles = "Admin")]
public class HospitalPaymentSettingsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly CashfreeCredentialStore _credentialStore;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHostEnvironment? _environment;

    public HospitalPaymentSettingsController(AppDbContext db, IConfiguration configuration,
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

    // Verify active Admin belongs to an active hospital, and enforce any explicit
    // MerchantOwners:Hospitals:<hospitalId>:UserId restriction when configured.
    private async Task<int?> GetOwnedHospitalIdAsync(CancellationToken ct)
    {
        if (!int.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var userId))
            return null;

        var user = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == userId, ct);

        if (user == null ||
            !user.IsActive ||
            user.Role != "Admin")
            return null;

        // Convert handles both int and int? HospitalId.
        var hospitalId = Convert.ToInt32(user.HospitalId);

        if (hospitalId <= 0)
            return null;

        if (!await _db.Hospitals.AsNoTracking()
                .AnyAsync(x => x.Id == hospitalId && x.IsActive, ct))
            return null;

        var ownerKey =
            $"MerchantOwners:Hospitals:{hospitalId}:UserId";
        var configuredOwner = _configuration[ownerKey];
        if (!string.IsNullOrWhiteSpace(configuredOwner))
        {
            return int.TryParse(configuredOwner, out var ownerId) && ownerId == userId
                ? hospitalId
                : null;
        }

        return hospitalId;
    }

    private IQueryable<CashfreeMerchantCredential> Credentials(int hospitalId) => _db.CashfreeMerchantCredentials
        .Where(x => x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                    x.MerchantType == CashfreeMerchantCredential.MerchantTypeHospital &&
                    x.HospitalId == hospitalId);

    private Task<CashfreeMerchantCredential?> Active(int hospitalId, string mode, CancellationToken ct) =>
        Credentials(hospitalId).SingleOrDefaultAsync(x => x.Mode == mode && x.IsActive && x.IsVerified && x.RetiredAt == null, ct);

    private Task<HospitalMerchantSetting?> Setting(int hospitalId, CancellationToken ct) =>
        _db.HospitalMerchantSettings.SingleOrDefaultAsync(x => x.HospitalId == hospitalId, ct);

    private async Task<object> BuildModeSummaryAsync(int hospitalId, string mode, CancellationToken ct)
    {
        var rows = await Credentials(hospitalId).AsNoTracking()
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

    private void Audit(int hospitalId, string action, string details)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return;
        var now = DateTime.UtcNow;
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = actorId,
            UserName = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Hospital Owner",
            Role = "Admin",
            ClinicId = hospitalId,
            Action = action,
            SystemAction = details,
            IsLoginActivity = false,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Browser = Request.Headers.UserAgent.ToString(),
            Timestamp = now,
            LoginTime = now
        });
    }

    private async Task<CashfreeMerchantCredential> Stage(int hospitalId, string mode, string appId, string secretKey, CancellationToken ct)
    {
        mode = PaymentModePolicy.NormalizeMode(mode);
        var version = (await Credentials(hospitalId).Where(x => x.Mode == mode).MaxAsync(x => (int?)x.Version, ct) ?? 0) + 1;
        var now = DateTime.UtcNow;
        var credential = new CashfreeMerchantCredential
        {
            Provider = CashfreeMerchantCredential.ProviderCashfree,
            MerchantType = CashfreeMerchantCredential.MerchantTypeHospital,
            HospitalId = hospitalId,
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

    private static void ResetVerification(HospitalMerchantSetting setting)
    {
        setting.IsEnabled = false;
        setting.IsCredentialVerified = false;
        setting.LastCredentialVerifiedAt = null;
        setting.CredentialVerificationMessage = null;
        setting.DeactivatedAt = DateTime.UtcNow;
    }

    private static void ResetKyc(HospitalMerchantSetting setting)
    {
        setting.KycStatus = HospitalMerchantSetting.KycNotStarted;
        setting.ProviderMerchantAccountId = null;
        setting.KycNotes = null;
        setting.KycSubmittedAt = null;
        setting.KycReviewedAt = null;
    }

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var ownedHospitalId = await GetOwnedHospitalIdAsync(ct);
        if (!ownedHospitalId.HasValue) return Forbid();
        var hospitalId = ownedHospitalId.Value;
        var setting = await Setting(hospitalId, ct);
        var envStatus = BuildEnvironmentStatus();
        var testSummary = await BuildModeSummaryAsync(hospitalId, PaymentModePolicy.TestMode, ct);
        var liveSummary = await BuildModeSummaryAsync(hospitalId, PaymentModePolicy.LiveMode, ct);

        if (setting == null || setting.Provider != "Cashfree")
            return Ok(new
            {
                exists = false,
                hospitalId,
                provider = "Cashfree",
                merchantName = "Hospital Owner",
                mode = "Test",
                isEnabled = false,
                credentialConfigured = false,
                environment = _environment?.EnvironmentName ?? (PaymentModePolicy.IsDevelopmentHost() ? "Development" : "Production"),
                allowLiveInDevelopment = PaymentModePolicy.IsLiveAllowedInDevelopment(_configuration, _environment),
                environmentStatus = envStatus,
                modes = new { test = testSummary, live = liveSummary }
            });

        var activeRow = await Credentials(hospitalId).AsNoTracking()
            .Where(x => x.Mode == setting.Mode && x.RetiredAt == null)
            .OrderByDescending(x => x.Version).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

        return Ok(new
        {
            exists = true,
            setting.Id,
            setting.HospitalId,
            setting.Provider,
            setting.MerchantName,
            setting.Mode,
            setting.IsEnabled,
            setting.KycStatus,
            setting.ProviderMerchantAccountId,
            setting.KycSubmittedAt,
            setting.KycReviewedAt,
            setting.CredentialReference,
            credentialConfigured = await Credentials(hospitalId).AnyAsync(x => x.Mode == setting.Mode && x.RetiredAt == null, ct),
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
        var ownedHospitalId = await GetOwnedHospitalIdAsync(ct);
        if (!ownedHospitalId.HasValue) return Forbid();
        var hospitalId = ownedHospitalId.Value;
        var rows = await Credentials(hospitalId).AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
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
        catch (CryptographicException) { return "Unavailable"; }
        catch (InvalidOperationException) { return "Unavailable"; }
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateHospitalPaymentSettingsDto dto, CancellationToken ct)
    {
        var ownedHospitalId = await GetOwnedHospitalIdAsync(ct);
        if (!ownedHospitalId.HasValue) return Forbid();
        var hospitalId = ownedHospitalId.Value;
        if (!PaymentModePolicy.IsValidMode(dto.Mode))
            return BadRequest(new { message = "Merchant mode must be Test or Live." });
        if (string.IsNullOrWhiteSpace(dto.MerchantName) || string.IsNullOrWhiteSpace(dto.AppId) || string.IsNullOrWhiteSpace(dto.SecretKey))
            return BadRequest(new { message = "Merchant name, App ID and Secret Key are required." });
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var setting = await Setting(hospitalId, ct);
        if (setting != null && setting.Provider == "Cashfree") return Conflict(new { message = "Merchant exists. Use PUT." });
        if (setting == null)
        {
            setting = new HospitalMerchantSetting { HospitalId = hospitalId };
            _db.HospitalMerchantSettings.Add(setting);
        }
        setting.Provider = "Cashfree";
        setting.MerchantName = dto.MerchantName.Trim();
        setting.Mode = dto.Mode;
        setting.CredentialReference = dto.CredentialReference?.Trim();
        ResetVerification(setting);
        ResetKyc(setting);
        setting.UpdatedAt = DateTime.UtcNow;
        var credential = await Stage(hospitalId, dto.Mode, dto.AppId, dto.SecretKey, ct);
        Audit(hospitalId, "Hospital Cashfree Merchant Created", $"Mode={dto.Mode}; pending verification");
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return StatusCode(201, new { message = "Credentials saved. Verify before enabling.", credentialId = credential.Id, hospitalId, setting.Mode, setting.IsEnabled });
    }

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] UpdateHospitalPaymentSettingsDto dto, CancellationToken ct)
    {
        var ownedHospitalId = await GetOwnedHospitalIdAsync(ct);
        if (!ownedHospitalId.HasValue) return Forbid();
        var hospitalId = ownedHospitalId.Value;
        if (!PaymentModePolicy.IsValidMode(dto.Mode))
            return BadRequest(new { message = "Merchant mode must be Test or Live." });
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
        var setting = await Setting(hospitalId, ct);
        if (setting == null || setting.Provider != "Cashfree") return NotFound(new { message = "Cashfree merchant not found. Use POST." });

        if (dto.SaveCredentialsOnly)
        {
            if (setting.IsEnabled && setting.Mode == dto.Mode)
                return Conflict(new { message = "Disable merchant before rotating credentials for the active mode." });

            var staged = await Stage(hospitalId, dto.Mode, dto.AppId!, dto.SecretKey!, ct);
            var stagedNow = DateTime.UtcNow;
            if (setting.Mode == dto.Mode)
            {
                ResetVerification(setting);
                if (dto.Mode == PaymentModePolicy.LiveMode) ResetKyc(setting);
                setting.UpdatedAt = stagedNow;
            }
            Audit(hospitalId, "Hospital Cashfree Credentials Saved", $"Mode={dto.Mode}; Version={staged.Version}; ActiveModeUnchanged={setting.Mode != dto.Mode}");
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(new { message = $"{dto.Mode} credentials staged for verification.", credentialId = staged.Id, hospitalId, setting.Mode, setting.IsEnabled, credentialMode = dto.Mode });
        }

        if (setting.IsEnabled && (rotating || setting.Mode != dto.Mode))
            return Conflict(new { message = "Disable merchant before rotating or changing mode." });
        var active = await Active(hospitalId, dto.Mode, ct);
        var hasPendingRotation = active != null &&
            await Credentials(hospitalId).AnyAsync(x => x.Mode == dto.Mode &&
                x.RetiredAt == null && x.Version > active.Version, ct);
        if (dto.IsEnabled && !IsFinancialEnvironmentAllowed(dto.Mode))
            return Conflict(new { message = PaymentModePolicy.GetEnvironmentMismatchMessage(_configuration, dto.Mode, _environment) });
        if (dto.IsEnabled && (active == null || !active.HasStoredCredentials() || hasPendingRotation))
            return Conflict(new { message = "Verified active credentials are required." });
        if (rotating && dto.Mode == PaymentModePolicy.LiveMode) ResetKyc(setting);
        var now = DateTime.UtcNow;
        setting.MerchantName = dto.MerchantName.Trim();
        setting.Mode = dto.Mode;
        if (dto.CredentialReference != null) setting.CredentialReference = dto.CredentialReference.Trim();
        CashfreeMerchantCredential? candidate = null;
        if (rotating) candidate = await Stage(hospitalId, dto.Mode, dto.AppId!, dto.SecretKey!, ct);
        setting.IsEnabled = dto.IsEnabled;
        // A staged replacement must not be represented as verified by an older key.
        var verified = !rotating && !hasPendingRotation && active != null && active.HasStoredCredentials();
        setting.IsCredentialVerified = verified;
        setting.LastCredentialVerifiedAt = verified ? active?.LastVerifiedAt : null;
        setting.CredentialVerificationMessage = verified ? active?.VerificationMessage : null;
        if (dto.IsEnabled) setting.ActivatedAt = now; else setting.DeactivatedAt = now;
        setting.UpdatedAt = now;
        Audit(hospitalId, "Hospital Cashfree Merchant Updated", $"Mode={dto.Mode}; Enabled={dto.IsEnabled}; RotationStaged={rotating}");
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { message = rotating ? "New credentials staged for verification." : "Merchant updated.", credentialId = candidate?.Id, hospitalId, setting.Mode, setting.IsEnabled });
    }

    // Automatically select the latest saved hospital credential for the requested mode.
    // In Test mode, create an unpaid verification order if no existing order ID is supplied.
    // Live mode uses a payment-method eligibility query without creating an order.
    // Explicit order lookup remains available for backward compatibility.
    [HttpPost("test-connection")]
    public async Task<IActionResult> TestConnection([FromBody] TestHospitalCashfreeCredentialsDto dto, CancellationToken ct)
    {
        var ownedHospitalId = await GetOwnedHospitalIdAsync(ct);
        if (!ownedHospitalId.HasValue) return Forbid();
        var hospitalId = ownedHospitalId.Value;
        if (!PaymentModePolicy.IsValidMode(dto.Mode))
            return BadRequest(new { message = "Merchant mode must be Test or Live." });

        var snapshot = await _db.HospitalMerchantSettings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.HospitalId == hospitalId, ct);
        if (snapshot == null || snapshot.Provider != "Cashfree")
            return NotFound(new { message = "Cashfree merchant not found. Save credentials first." });
        if (snapshot.IsEnabled && snapshot.Mode == dto.Mode)
            return Conflict(new { message = "Disable merchant before verifying credentials for the active mode." });

        var candidate = await Credentials(hospitalId).AsNoTracking()
            .Where(x => x.Mode == dto.Mode && x.RetiredAt == null)
            .OrderByDescending(x => x.Version).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);
        if (candidate == null) return NotFound(new { message = $"{dto.Mode} credential not found. Save {dto.Mode} credentials first." });
        if (dto.CredentialId.HasValue && dto.CredentialId.Value != candidate.Id)
            return Conflict(new { message = "Verify the latest credential version." });
        if (!candidate.HasStoredCredentials())
            return Conflict(new { message = "Stored credentials are missing." });

        if (!IsFinancialEnvironmentAllowed(dto.Mode))
            return Conflict(new { message = PaymentModePolicy.GetEnvironmentMismatchMessage(_configuration, dto.Mode, _environment) });

        var orderReference = dto.OrderId?.Trim();
        var automatic = string.IsNullOrWhiteSpace(orderReference);
        var eligibilityProbe = automatic && dto.Mode == "Live";
        var sandboxOrder = automatic && dto.Mode == "Test";
        if (sandboxOrder)
            orderReference = $"hosp_verify_{Guid.NewGuid():N}";

        var probeError = await ProbeCashfreeAsync(
            hospitalId, dto.Mode, candidate, automatic, eligibilityProbe, sandboxOrder, orderReference, ct);
        if (probeError != null) return probeError;

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await GetOwnedHospitalIdAsync(ct) != hospitalId) return Forbid();
        var setting = await Setting(hospitalId, ct);
        var current = await Credentials(hospitalId).SingleOrDefaultAsync(x => x.Id == candidate.Id && x.Mode == dto.Mode && x.RetiredAt == null, ct);
        if (setting == null || setting.Provider != "Cashfree" || (setting.IsEnabled && setting.Mode == dto.Mode) ||
            setting.UpdatedAt != snapshot.UpdatedAt || current == null || current.UpdatedAt != candidate.UpdatedAt ||
            current.Version != candidate.Version ||
            current.EncryptedAppId != candidate.EncryptedAppId ||
            current.EncryptedSecretKey != candidate.EncryptedSecretKey)
            return Conflict(new { message = "Merchant state or credentials changed during verification." });
        var latest = await Credentials(hospitalId).Where(x => x.Mode == dto.Mode).MaxAsync(x => x.Version, ct);
        if (current.Version != latest) return Conflict(new { message = "Verify the latest credential version." });
        var now = DateTime.UtcNow;
        var old = await Credentials(hospitalId).Where(x => x.Mode == dto.Mode && x.Id != current.Id && x.RetiredAt == null).ToListAsync(ct);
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
        Audit(hospitalId, "Hospital Cashfree Credentials Verified", $"Mode={dto.Mode}; Version={current.Version}");
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { message = $"{dto.Mode} Cashfree credentials verified.", credentialId = current.Id, isVerified = true, hospitalId, mode = dto.Mode, verificationMessage = current.VerificationMessage });
    }

    private async Task RecordVerificationFailureAsync(int hospitalId, CashfreeMerchantCredential candidate, string requestedMode, string message)
    {
        var safeMessage = message.Length > 500 ? message[..500] : message;
        await _db.CashfreeMerchantCredentials
            .Where(x => x.Id == candidate.Id && x.HospitalId == hospitalId && x.Mode == requestedMode && !x.IsActive)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.IsVerified, false)
                .SetProperty(x => x.VerificationMessage, safeMessage), CancellationToken.None);
        Audit(hospitalId, "Hospital Cashfree Verification Failed", $"Mode={requestedMode}; Version={candidate.Version}; Reason={safeMessage}");
        await _db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<IActionResult?> ProbeCashfreeAsync(
        int hospitalId, string requestedMode, CashfreeMerchantCredential candidate,
        bool automatic, bool eligibilityProbe, bool sandboxOrder, string? orderReference, CancellationToken ct)
    {
        try
        {
            PaymentModePolicy.EnsureModeAllowed(requestedMode, candidate.Mode);
            var appId = _credentialStore.DecryptAppId(candidate.EncryptedAppId);
            var secretKey = _credentialStore.DecryptSecretKey(candidate.EncryptedSecretKey);
            if (!PaymentModePolicy.AreCredentialKeysCompatibleWithMode(requestedMode, appId, secretKey, out var keyError))
            {
                await RecordVerificationFailureAsync(hospitalId, candidate, requestedMode, keyError);
                return StatusCode(422, new { message = keyError, isVerified = false, mode = requestedMode });
            }

            var root = PaymentModePolicy.GetGatewayBaseUrl(candidate.Mode);
            if (sandboxOrder && !string.Equals(root, "https://sandbox.cashfree.com/pg/", StringComparison.Ordinal))
                return Conflict(new { message = "Sandbox gateway configuration is invalid." });

            using var request = new HttpRequestMessage(
                automatic ? HttpMethod.Post : HttpMethod.Get,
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
                    customer_details = new
                    {
                        customer_id = $"hospital_{hospitalId}_credential_check",
                        customer_phone = "9999999999"
                    },
                    order_note = "Hospital Sandbox credential verification only - do not pay",
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(20).ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture)
                });
            }

            using var client = _httpClientFactory.CreateClient("CashfreePG");
            client.Timeout = TimeSpan.FromSeconds(20);
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                await RecordVerificationFailureAsync(hospitalId, candidate, requestedMode, $"Cashfree {requestedMode} verification unsuccessful (HTTP {(int)response.StatusCode}).");
                return StatusCode(422, new { message = "Cashfree verification unsuccessful. Check credentials, mode and gateway access.", gatewayStatus = (int)response.StatusCode, isVerified = false, mode = requestedMode });
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (eligibilityProbe)
            {
                var methods = document.RootElement;
                if (methods.ValueKind != JsonValueKind.Array || !methods.EnumerateArray().Any(item =>
                    item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("entity_type", out var type) && type.ValueKind == JsonValueKind.String &&
                    type.GetString() == "payment_methods" &&
                    item.TryGetProperty("entity_value", out var method) && method.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(method.GetString()) &&
                    item.TryGetProperty("eligibility", out var eligible) && eligible.ValueKind == JsonValueKind.True))
                {
                    await RecordVerificationFailureAsync(hospitalId, candidate, requestedMode, "Cashfree Live eligibility check did not confirm an eligible payment method.");
                    return StatusCode(422, new { message = "Cashfree did not confirm an eligible payment method. Check merchant access or use an existing order for verification.", isVerified = false, mode = requestedMode });
                }
                return null;
            }

            var order = document.RootElement;
            if (order.ValueKind != JsonValueKind.Object ||
                !order.TryGetProperty("order_id", out var orderId) ||
                orderId.ValueKind != JsonValueKind.String ||
                !string.Equals(orderId.GetString(), orderReference, StringComparison.Ordinal))
            {
                await RecordVerificationFailureAsync(hospitalId, candidate, requestedMode, "Cashfree order identity could not be verified.");
                return StatusCode(422, new { message = "Cashfree order identity could not be verified.", isVerified = false, mode = requestedMode });
            }
            if (sandboxOrder &&
                (!order.TryGetProperty("order_amount", out var amount) ||
                 amount.ValueKind != JsonValueKind.Number ||
                 !amount.TryGetDecimal(out var value) || value != 1.00m ||
                 !order.TryGetProperty("order_currency", out var currency) ||
                 currency.ValueKind != JsonValueKind.String || currency.GetString() != "INR" ||
                 !order.TryGetProperty("order_status", out var status) ||
                 status.ValueKind != JsonValueKind.String || status.GetString() != "ACTIVE"))
            {
                await RecordVerificationFailureAsync(hospitalId, candidate, requestedMode, "Unexpected Cashfree verification order response.");
                return StatusCode(422, new { message = "Unexpected Cashfree verification order response.", isVerified = false, mode = requestedMode });
            }
            return null;
        }
        catch (CryptographicException) { return Conflict(new { message = "Stored credentials could not be decrypted." }); }
        catch (InvalidOperationException) { return Conflict(new { message = "Stored credentials could not be read." }); }
        catch (JsonException) { return StatusCode(502, new { message = "Invalid Cashfree verification response." }); }
        catch (FormatException) { return BadRequest(new { message = "Invalid credential format." }); }
        catch (HttpRequestException) { return StatusCode(502, new { message = "Cashfree connection failed." }); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return StatusCode(504, new { message = "Cashfree connection timed out." }); }
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        var ownedHospitalId = await GetOwnedHospitalIdAsync(ct);
        if (!ownedHospitalId.HasValue) return Forbid();
        var hospitalId = ownedHospitalId.Value;
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var setting = await Setting(hospitalId, ct);
        if (setting == null || setting.Provider != "Cashfree") return NotFound();
        var rows = await Credentials(hospitalId).Where(x => x.RetiredAt == null).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var row in rows) { row.IsActive = false; row.RetiredAt = now; row.UpdatedAt = now; }
        ResetVerification(setting); ResetKyc(setting); setting.UpdatedAt = now;
        Audit(hospitalId, "Hospital Cashfree Merchant Retired", $"CredentialsRetired={rows.Count}");
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { message = "Merchant disabled and credentials retired.", retiredCredentials = rows.Count, historicalRecordsPreserved = true });
    }
}
