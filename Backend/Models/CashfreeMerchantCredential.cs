
using System;
using System.ComponentModel.DataAnnotations;

namespace AuthDemo.Models;

/// <summary>
/// Cashfree merchant credentials for the CMS owner
/// or a specific parent hospital.
///
/// All branches belonging to a hospital share its
/// Cashfree merchant credentials.
///
/// Historical payment operations must use the
/// credential version pinned to the original payment.
/// </summary>
public class CashfreeMerchantCredential
{
    // ==============================
    // Constants
    // ==============================

    public const string MerchantTypeCms = "CMS";
    public const string MerchantTypeHospital = "Hospital";

    public const string ProviderCashfree = "Cashfree";

    public const string ModeTest = "Test";
    public const string ModeLive = "Live";

    // ==============================
    // Primary Key
    // ==============================

    public int Id { get; set; }

    // ==============================
    // Payment Provider
    // ==============================

    [Required, MaxLength(30)]
    public string Provider { get; set; } = ProviderCashfree;

    // ==============================
    // Merchant Ownership
    // ==============================

    [Required, MaxLength(20)]
    public string MerchantType { get; set; } = "";

    // Null for CMS owner.
    // Required for hospital merchants.
    public int? HospitalId { get; set; }

    // ==============================
    // Payment Environment
    // ==============================

    [Required, MaxLength(20)]
    public string Mode { get; set; } = ModeTest;

    // ==============================
    // Cashfree API Credentials
    // ==============================

    // Cashfree App ID, also known as Client ID.
    // Encrypt before storing in the database.
    [Required]
    public string EncryptedAppId { get; set; } = "";

    // Cashfree Secret Key, also known as Client Secret.
    // Encrypt before storing in the database.
    [Required]
    public string EncryptedSecretKey { get; set; } = "";

    // Never return encrypted or decrypted credentials
    // directly through API responses.

    // ==============================
    // Credential Versioning
    // ==============================

    public int Version { get; set; } = 1;

    // Only active and verified credentials should
    // be selected for new payment operations.
    public bool IsActive { get; set; } = false;

    // ==============================
    // Credential Verification
    // ==============================

    public bool IsVerified { get; set; } = false;

    public DateTime? LastVerifiedAt { get; set; }

    [MaxLength(500)]
    public string? VerificationMessage { get; set; }

    // ==============================
    // Audit Information
    // ==============================

    public DateTime CreatedAt { get; set; }
        = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; }
        = DateTime.UtcNow;

    public DateTime? ActivatedAt { get; set; }

    public DateTime? RetiredAt { get; set; }

    // ==============================
    // Merchant Ownership Validation
    // ==============================

    public bool MatchesMerchant(
        string merchantType,
        int? hospitalId,
        string mode)
    {
        if (!string.Equals(
                mode,
                ModeTest,
                StringComparison.Ordinal)
            && !string.Equals(
                mode,
                ModeLive,
                StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(
                Provider,
                ProviderCashfree,
                StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(
                MerchantType,
                merchantType,
                StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(
                Mode,
                mode,
                StringComparison.Ordinal))
        {
            return false;
        }

        if (merchantType == MerchantTypeCms)
        {
            return HospitalId == null
                && hospitalId == null;
        }

        if (merchantType == MerchantTypeHospital)
        {
            return hospitalId.HasValue
                && hospitalId.Value > 0
                && HospitalId == hospitalId;
        }

        return false;
    }

    // ==============================
    // Credential Availability
    // ==============================

    public bool HasStoredCredentials()
    {
        return !string.IsNullOrWhiteSpace(EncryptedAppId)
            && !string.IsNullOrWhiteSpace(EncryptedSecretKey);
    }

    // ==============================
    // New Payment Validation
    // ==============================

    public bool CanUseForNewPayments(
        string merchantType,
        int? hospitalId,
        string mode)
    {
        return Id > 0
            && IsActive
            && IsVerified
            && RetiredAt == null
            && HasStoredCredentials()
            && MatchesMerchant(
                merchantType,
                hospitalId,
                mode);
    }

    // ==============================
    // Historical Payment Validation
    // ==============================

    // Retired credentials may still be required for
    // refunds, webhooks and settlement reconciliation.
    public bool MatchesHistoricalPayment(
        string merchantType,
        int? hospitalId,
        string mode)
    {
        return Id > 0
            && HasStoredCredentials()
            && MatchesMerchant(
                merchantType,
                hospitalId,
                mode);
    }

    public bool MatchesHistoricalHospitalSettlement(
        int hospitalId,
        string mode)
    {
        return MatchesHistoricalPayment(
            MerchantTypeHospital,
            hospitalId,
            mode);
    }

    public bool MatchesHistoricalCmsPayment(string mode)
    {
        return MatchesHistoricalPayment(
            MerchantTypeCms,
            null,
            mode);
    }
}
