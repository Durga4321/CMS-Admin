
using System;
using System.ComponentModel.DataAnnotations;

namespace AuthDemo.Models;

public class CmsOwnerMerchantSetting
{
    // ==============================
    // Payment Gateway Constants
    // ==============================

    public const string ProviderCashfree = "Cashfree";

    public const string ModeTest = "Test";
    public const string ModeLive = "Live";

    public const string KycNotStarted = "NotStarted";
    public const string KycPending = "Pending";
    public const string KycApproved = "Approved";
    public const string KycRejected = "Rejected";

    // ==============================
    // Merchant Configuration
    // ==============================

    public int Id { get; set; }

    [Required, MaxLength(100)]
    public string Provider { get; set; } = ProviderCashfree;

    [Required, MaxLength(150)]
    public string MerchantName { get; set; } = "CMS Owner";

    [Required, MaxLength(20)]
    public string Mode { get; set; } = ModeTest;

    public bool IsEnabled { get; set; } = false;

    // ==============================
    // Secure Credential Reference
    // ==============================

    // Reference to securely managed merchant credentials.
    // Actual API secrets must not be stored in this model.
    [MaxLength(200)]
    public string? CredentialReference { get; set; }

    // ==============================
    // Credential Verification
    // ==============================

    public bool IsCredentialVerified { get; set; } = false;

    public DateTime? LastCredentialVerifiedAt { get; set; }

    // Sanitized verification message.
    // Never store API keys or raw gateway responses here.
    [MaxLength(500)]
    public string? CredentialVerificationMessage { get; set; }

    // ==============================
    // Merchant Account and KYC
    // ==============================

    [Required, MaxLength(30)]
    public string KycStatus { get; set; } = KycNotStarted;

    [MaxLength(150)]
    public string? ProviderMerchantAccountId { get; set; }

    [MaxLength(500)]
    public string? KycNotes { get; set; }

    public DateTime? KycSubmittedAt { get; set; }

    public DateTime? KycReviewedAt { get; set; }

    // ==============================
    // Merchant Activation
    // ==============================

    public DateTime? ActivatedAt { get; set; }

    public DateTime? DeactivatedAt { get; set; }

    // ==============================
    // Audit Information
    // ==============================

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
