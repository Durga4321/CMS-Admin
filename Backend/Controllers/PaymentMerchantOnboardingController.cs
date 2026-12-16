using System.Security.Claims;
using System;
using System.Linq;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Controllers;

public sealed class ReviewMerchantOnboardingDto
{
    public string Status { get; set; } = "UnderReview";
    public string? ProviderMerchantAccountId { get; set; }
    public string? Notes { get; set; }
    [System.ComponentModel.DataAnnotations.RegularExpression("^(Test|Live)$")]
    public string? Mode { get; set; }
}

[ApiController]
[Route("api/hospital/payment-onboarding")]
[Authorize(Roles = "Admin")]
public sealed class HospitalPaymentOnboardingController : ControllerBase
{
    private readonly AppDbContext _db;
    public HospitalPaymentOnboardingController(AppDbContext db) => _db = db;
    // Resolve hospital from the current database user, not an unverified request parameter.
    private async Task<int?> GetHospitalIdAsync()
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return null;
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        if (user == null || !user.IsActive || user.Role != "Admin") return null;
        var hospitalId = Convert.ToInt32(user.HospitalId);
        return hospitalId > 0 ? hospitalId : null;
    }

    private Task<bool> HasActiveCredentialsAsync(string provider, int hospitalId, string mode) =>
        MerchantCredentialLookup.HasActiveCredentialsAsync(_db, provider, CashfreeMerchantCredential.MerchantTypeHospital, hospitalId, mode);

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var hospitalId = await GetHospitalIdAsync();
        if (!hospitalId.HasValue) return Forbid();
        var setting = await _db.HospitalMerchantSettings.AsNoTracking().SingleOrDefaultAsync(x => x.HospitalId == hospitalId.Value);
        return Ok(setting == null ? new { status = "NotStarted", providerMerchantAccountId = (string?)null, notes = (string?)null, submittedAt = (DateTime?)null, reviewedAt = (DateTime?)null } : new { status = setting.KycStatus, providerMerchantAccountId = setting.ProviderMerchantAccountId, notes = setting.KycNotes, submittedAt = setting.KycSubmittedAt, reviewedAt = setting.KycReviewedAt });
    }

    [HttpPost("submit")]
    public async Task<IActionResult> Submit()
    {
        var hospitalId = await GetHospitalIdAsync();
        if (!hospitalId.HasValue) return Forbid();
        var setting = await _db.HospitalMerchantSettings.SingleOrDefaultAsync(x => x.HospitalId == hospitalId.Value);
        if (setting == null) return Conflict(new { message = "Save hospital merchant settings before submitting onboarding." });
        if (setting.KycStatus == "Approved") return Conflict(new { message = "Merchant is already approved." });
        if (setting.Mode is not ("Test" or "Live") || !await HasActiveCredentialsAsync(setting.Provider, hospitalId.Value, setting.Mode))
            return Conflict(new { message = "Configure and verify active merchant credentials for the selected mode before submitting." });
        setting.KycStatus = "Submitted";
        setting.KycSubmittedAt = DateTime.UtcNow;
        setting.KycNotes = null;
        if (int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId))
            _db.AuditLogs.Add(new AuditLog { UserId = actorId, UserName = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Admin", Role = "Admin", ClinicId = hospitalId.Value, Action = "Hospital Payment Merchant Onboarding Submitted", SystemAction = "Hospital merchant KYC/onboarding submitted for Super Admin review.", IsLoginActivity = false, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(), Browser = Request.Headers.UserAgent.ToString(), Timestamp = DateTime.UtcNow, LoginTime = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return Ok(new { message = "Merchant onboarding submitted for Super Admin review. Provider KYC approval still occurs outside this application.", status = setting.KycStatus, submittedAt = setting.KycSubmittedAt });
    }
}

internal static class MerchantCredentialLookup
{
    public static Task<bool> HasActiveCredentialsAsync(
        AppDbContext db, string? provider, string merchantType, int? hospitalId, string mode) =>
        string.Equals(provider, "Cashfree", StringComparison.Ordinal)
            ? db.CashfreeMerchantCredentials.AsNoTracking().AnyAsync(x =>
                x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                x.MerchantType == merchantType && x.HospitalId == hospitalId &&
                x.Mode == mode && x.IsActive && x.IsVerified && x.RetiredAt == null &&
                x.EncryptedAppId != "" && x.EncryptedSecretKey != "")
            : db.RazorpayMerchantCredentials.AsNoTracking().AnyAsync(x =>
                x.MerchantType == merchantType && x.HospitalId == hospitalId &&
                x.Mode == mode && x.IsActive && x.KeyId != "" &&
                x.EncryptedKeySecret != "" && x.EncryptedWebhookSecret != "");
}

[ApiController]
[Route("api/platform/payment-onboarding")]
[Authorize(Roles = "SuperAdmin")]
public sealed class PlatformPaymentOnboardingController : ControllerBase
{
    private readonly AppDbContext _db;
    public PlatformPaymentOnboardingController(AppDbContext db) { _db = db; }

    private Task<bool> HasActiveCredentialsAsync(string? provider, string merchantType, int? hospitalId, string mode) =>
        MerchantCredentialLookup.HasActiveCredentialsAsync(_db, provider, merchantType, hospitalId, mode);

    private void AddAudit(string action, string detail, int? hospitalId = null)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return;
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            UserName = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "SuperAdmin",
            Role = "SuperAdmin",
            ClinicId = hospitalId,
            Action = action,
            SystemAction = detail,
            IsLoginActivity = false,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Browser = Request.Headers.UserAgent.ToString(),
            Timestamp = DateTime.UtcNow,
            LoginTime = DateTime.UtcNow
        });
    }

    [HttpGet("hospitals")]
    public async Task<IActionResult> Hospitals()
    {
        var rows = await _db.HospitalMerchantSettings.AsNoTracking().OrderBy(x => x.HospitalId)
            .Select(x => new { x.HospitalId, x.MerchantName, x.Mode, x.IsEnabled, x.KycStatus, x.ProviderMerchantAccountId, x.KycNotes, x.KycSubmittedAt, x.KycReviewedAt }).ToListAsync();
        return Ok(rows);
    }

    [HttpPut("hospitals/{hospitalId:int}")]
    public async Task<IActionResult> ReviewHospital(int hospitalId, [FromBody] ReviewMerchantOnboardingDto dto)
    {
        if (dto.Status is not ("NotStarted" or "Submitted" or "UnderReview" or "Approved" or "Rejected")) return BadRequest(new { message = "Invalid onboarding status." });
        var setting = await _db.HospitalMerchantSettings.SingleOrDefaultAsync(x => x.HospitalId == hospitalId);
        if (setting == null) return NotFound(new { message = "Hospital merchant settings not found." });
        var accountId = dto.ProviderMerchantAccountId?.Trim() ?? setting.ProviderMerchantAccountId;
        if (dto.Status == "Approved")
        {
            if (setting.KycStatus is not ("Submitted" or "UnderReview"))
                return Conflict(new { message = "Merchant onboarding must be submitted before approval." });
            var checkMode = dto.Mode is "Test" or "Live" ? dto.Mode : setting.Mode;
            if (checkMode is not ("Test" or "Live") ||
                !await HasActiveCredentialsAsync(setting.Provider, "Hospital", hospitalId, checkMode))
                return Conflict(new { message = "Approval requires active verified credentials for the selected mode." });
            // An authorized reviewer must independently confirm Cashfree KYC approval.
        }
        setting.KycStatus = dto.Status; setting.ProviderMerchantAccountId = accountId; setting.KycNotes = dto.Notes?.Trim(); setting.KycReviewedAt = DateTime.UtcNow;
        if (dto.Status == "Submitted" && !setting.KycSubmittedAt.HasValue) setting.KycSubmittedAt = DateTime.UtcNow;
        if (dto.Status == "Rejected") setting.IsEnabled = false;
        AddAudit("Hospital Payment Merchant KYC Review", $"Hospital {hospitalId}: status changed to {dto.Status}; provider account ID {(string.IsNullOrWhiteSpace(accountId) ? "not supplied" : "recorded")}.", hospitalId);
        await _db.SaveChangesAsync();
        return Ok(new { setting.HospitalId, setting.KycStatus, setting.ProviderMerchantAccountId, setting.KycReviewedAt, setting.IsEnabled });
    }

    [HttpGet("cms-owner")]
    public async Task<IActionResult> CmsOwner()
    {
        var x = await _db.CmsOwnerMerchantSettings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1);
        if (x == null) return Ok(new { status = "NotStarted", providerMerchantAccountId = (string?)null, notes = (string?)null });
        return Ok(new { status = x.KycStatus, providerMerchantAccountId = x.ProviderMerchantAccountId, notes = x.KycNotes, submittedAt = x.KycSubmittedAt, reviewedAt = x.KycReviewedAt, x.Mode, x.IsEnabled });
    }

    [HttpPost("cms-owner/submit")]
    public async Task<IActionResult> SubmitCmsOwner()
    {
        var setting = await _db.CmsOwnerMerchantSettings.SingleOrDefaultAsync(x => x.Id == 1);
        if (setting == null) return Conflict(new { message = "Save CMS Owner merchant settings before submitting onboarding." });
        if (setting.KycStatus == "Approved") return Conflict(new { message = "CMS Owner merchant is already approved." });
        var hasTestOrLiveActive = await HasActiveCredentialsAsync(setting.Provider, "CMS", null, setting.Mode)
            || await HasActiveCredentialsAsync(setting.Provider, "CMS", null, "Live");
        if (setting.Mode is not ("Test" or "Live") || !hasTestOrLiveActive)
            return Conflict(new { message = "Configure and verify active CMS Owner credentials (via Test Connection) before submitting onboarding." });
        setting.KycStatus = "Submitted";
        setting.KycSubmittedAt = DateTime.UtcNow;
        setting.KycNotes = null;
        AddAudit("CMS Owner Payment Merchant Onboarding Submitted", "CMS Owner merchant KYC/onboarding submitted for review.");
        await _db.SaveChangesAsync();
        return Ok(new { message = "CMS Owner onboarding submitted. Approve onboarding with your Cashfree merchant account ID to enable Live mode.", status = setting.KycStatus, submittedAt = setting.KycSubmittedAt });
    }

    [HttpPut("cms-owner")]
    public async Task<IActionResult> ReviewCmsOwner([FromBody] ReviewMerchantOnboardingDto dto)
    {
        if (dto.Status is not ("NotStarted" or "Submitted" or "UnderReview" or "Approved" or "Rejected")) return BadRequest(new { message = "Invalid onboarding status." });
        var setting = await _db.CmsOwnerMerchantSettings.SingleOrDefaultAsync(x => x.Id == 1);
        if (setting == null) return NotFound(new { message = "Save CMS Owner merchant settings before onboarding review." });
        var accountId = dto.ProviderMerchantAccountId?.Trim() ?? setting.ProviderMerchantAccountId;
        if (dto.Status == "Approved")
        {
            if (setting.KycStatus is "Rejected")
                return Conflict(new { message = "Rejected CMS Owner onboarding must be resubmitted before approval." });
            var checkMode = dto.Mode is "Test" or "Live" ? dto.Mode : setting.Mode;
            var hasVerifiedForMode = checkMode is "Test" or "Live" &&
                await HasActiveCredentialsAsync(setting.Provider, "CMS", null, checkMode);
            if (!hasVerifiedForMode && string.IsNullOrWhiteSpace(dto.Mode) && setting.Mode != "Live")
                hasVerifiedForMode = await HasActiveCredentialsAsync(setting.Provider, "CMS", null, "Live");
            if (!hasVerifiedForMode)
                return Conflict(new { message = "Approval requires active verified CMS credentials for the selected mode." });
            if (!setting.KycSubmittedAt.HasValue)
                setting.KycSubmittedAt = DateTime.UtcNow;
        }
        setting.KycStatus = dto.Status; setting.ProviderMerchantAccountId = accountId; setting.KycNotes = dto.Notes?.Trim(); setting.KycReviewedAt = DateTime.UtcNow;
        if (dto.Status == "Submitted" && !setting.KycSubmittedAt.HasValue) setting.KycSubmittedAt = DateTime.UtcNow;
        if (dto.Status == "Rejected") setting.IsEnabled = false;
        AddAudit("CMS Owner Payment Merchant KYC Review", $"CMS Owner merchant status changed to {dto.Status}; provider account ID {(string.IsNullOrWhiteSpace(accountId) ? "not supplied" : "recorded")}.");
        await _db.SaveChangesAsync();
        return Ok(new { setting.KycStatus, setting.ProviderMerchantAccountId, setting.KycReviewedAt, setting.IsEnabled });
    }
}
