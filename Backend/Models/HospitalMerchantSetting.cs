
using System;
using System.ComponentModel.DataAnnotations;

namespace AuthDemo.Models;

public class HospitalMerchantSetting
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
    // Primary Key
    // ==============================

    public int Id { get; set; }

    // ==============================
    // Hospital Ownership
    // ==============================

    // All branches belonging to this hospital
    // will use the parent hospital merchant account.
    [Required]
    public int HospitalId { get; set; }

    // ==============================
    // Merchant Configuration
    // ==============================

    [Required, MaxLength(100)]
    public string Provider { get; set; } = ProviderCashfree;

    [Required, MaxLength(150)]
    public string MerchantName { get; set; } = "";

    [Required, MaxLength(20)]
    public string Mode { get; set; } = ModeTest;

    public bool IsEnabled { get; set; } = false;

    // ==============================
    // Secure Credential Reference
    // ==============================

    // Reference to securely managed merchant credentials.
    // Never store plaintext API secrets in this model.
    [MaxLength(200)]
    public string? CredentialReference { get; set; }

    // ==============================
    // Credential Verification
    // ==============================

    public bool IsCredentialVerified { get; set; } = false;

    public DateTime? LastCredentialVerifiedAt { get; set; }

    // Store only sanitized verification messages.
    // Never include API keys or raw gateway responses.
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
