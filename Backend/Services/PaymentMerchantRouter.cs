using System;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Services;

// =====================================================
// PAYMENTS - CASHFREE MERCHANT ROUTER
//
// CMS OWNER:
//     Subscription payments.
//
// HOSPITAL:
//     Patient billing, appointment payments,
//     QR payments and payment links.
//
// BRANCH:
//     Inherits the parent hospital merchant.
//
// HISTORICAL CREDENTIALS:
//     Refunds, recovery, settlements and reconciliation.
//
// IMPORTANT:
// Never fall back to CMS owner credentials when
// hospital merchant credentials are unavailable.
// =====================================================

public class PaymentMerchantRouter
{
    private readonly AppDbContext _db;
    private readonly CashfreeCredentialStore? _credentialStore;

    private const string SupportedProvider = "Cashfree";

    // Keep existing one-argument callers compatible. ASP.NET Core DI
    // supplies the registered credential store in normal application use.
    public PaymentMerchantRouter(
        AppDbContext db,
        CashfreeCredentialStore? credentialStore = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _credentialStore = credentialStore;
    }

    // =====================================================
    // VALIDATE CASHFREE GATEWAY MODE
    // Mode comes from persisted merchant settings for new payments
    // or the original transaction for historical operations.
    // No global application payment mode is required.
    // =====================================================

    private static void ValidateMode(string mode)
    {
        if (!PaymentModePolicy.IsValidMode(mode))
        {
            throw new InvalidOperationException(
                "Invalid Cashfree merchant mode.");
        }
    }

    // =====================================================
    // VALIDATE HOSPITAL ID
    // =====================================================

    private static void ValidateHospitalId(int hospitalId)
    {
        if (hospitalId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(hospitalId),
                "Valid HospitalId is required.");
        }
    }

    // =====================================================
    // VALIDATE MERCHANT OWNERSHIP SCOPE
    // =====================================================

    private static void ValidateMerchantScope(
        string merchantType,
        int? hospitalId)
    {
        if (merchantType ==
            CashfreeMerchantCredential.MerchantTypeCms)
        {
            if (hospitalId.HasValue)
            {
                throw new InvalidOperationException(
                    "CMS owner credentials must not belong " +
                    "to an individual hospital.");
            }

            return;
        }

        if (merchantType ==
            CashfreeMerchantCredential.MerchantTypeHospital)
        {
            if (!hospitalId.HasValue ||
                hospitalId.Value <= 0)
            {
                throw new InvalidOperationException(
                    "Hospital merchant credentials require " +
                    "a valid HospitalId.");
            }

            return;
        }

        throw new InvalidOperationException(
            "Unsupported Cashfree merchant type.");
    }

    // =====================================================
    // VALIDATE MERCHANT CONFIGURATION
    // =====================================================

    private static void ValidateMerchant(
        string provider,
        string mode,
        bool isEnabled,
        bool isCredentialVerified,
        string kycStatus,
        string? providerMerchantAccountId)
    {
        if (!string.Equals(
                provider,
                SupportedProvider,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Only Cashfree payment gateway is supported.");
        }

        ValidateMode(mode);

        if (!isEnabled)
        {
            throw new InvalidOperationException(
                "Cashfree merchant is disabled.");
        }

        if (!isCredentialVerified)
        {
            throw new InvalidOperationException(
                "Cashfree merchant credentials must be verified " +
                "before accepting new payments.");
        }
    }

    // =====================================================
    // GET ACTIVE VERIFIED CASHFREE CREDENTIAL
    //
    // Used only for new payments.
    //
    // Retired, disabled and unverified credentials
    // cannot create new gateway payments.
    // =====================================================

    private async Task<CashfreeMerchantCredential>
        GetActiveCredentialAsync(
            string merchantType,
            int? hospitalId,
            string mode,
            CancellationToken ct = default)
    {
        ValidateMode(mode);

        ValidateMerchantScope(
            merchantType,
            hospitalId);

        var credentials =
            await _db.CashfreeMerchantCredentials
                .AsNoTracking()
                .Where(x =>
                    x.Provider == SupportedProvider &&
                    x.MerchantType == merchantType &&
                    x.HospitalId == hospitalId &&
                    x.Mode == mode &&
                    x.IsActive &&
                    x.IsVerified &&
                    x.RetiredAt == null)
                .Take(2)
                .ToListAsync(ct);

        // Never arbitrarily select a credential when
        // multiple active credential versions exist.

        if (credentials.Count > 1)
        {
            throw new InvalidOperationException(
                "Multiple active Cashfree credentials exist " +
                "for this merchant and mode. " +
                "Resolve the credential configuration.");
        }

        if (credentials.Count == 0)
        {
            throw new InvalidOperationException(
                "Active and verified Cashfree credentials " +
                "are required.");
        }

        var credential = credentials[0];

        if (!credential.HasStoredCredentials() ||
            !credential.CanUseForNewPayments(
                merchantType,
                hospitalId,
                mode))
        {
            throw new InvalidOperationException(
                "The selected Cashfree credential is not " +
                "eligible for new payments.");
        }

        // CMS subscription readiness must include local key readability
        // when the credential store is available through DI. This does not
        // replace gateway verification or financial environment isolation.
        // Leave hospital and historical credential routing unchanged.
        if (merchantType == CashfreeMerchantCredential.MerchantTypeCms &&
            _credentialStore != null &&
            !_credentialStore.CanDecryptCredentials(
                credential.EncryptedAppId,
                credential.EncryptedSecretKey))
        {
            throw new InvalidOperationException(
                "Stored CMS Cashfree credentials cannot be read. " +
                "Review the configured Data Protection keys.");
        }

        // Do not route new payments through an older verified key
        // while a newer credential is awaiting verification.
        var hasPendingRotation =
            await _db.CashfreeMerchantCredentials
                .AsNoTracking()
                .AnyAsync(x =>
                    x.Provider == SupportedProvider &&
                    x.MerchantType == merchantType &&
                    x.HospitalId == hospitalId &&
                    x.Mode == mode &&
                    x.RetiredAt == null &&
                    x.Version > credential.Version, ct);

        if (hasPendingRotation)
        {
            throw new InvalidOperationException(
                "A newer Cashfree credential is awaiting verification.");
        }

        return credential;
    }

    // =====================================================
    // LOAD CMS OWNER MERCHANT SETTINGS
    // =====================================================

    private async Task<CmsOwnerMerchantSetting>
        LoadSubscriptionMerchantAsync(
            CancellationToken ct = default)
    {
        var merchant =
            await _db.CmsOwnerMerchantSettings
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id == 1,
                    ct);

        if (merchant == null)
        {
            throw new InvalidOperationException(
                "CMS subscription merchant is not configured.");
        }

        ValidateMerchant(
            merchant.Provider,
            merchant.Mode,
            merchant.IsEnabled,
            merchant.IsCredentialVerified,
            merchant.KycStatus,
            merchant.ProviderMerchantAccountId);

        return merchant;
    }

    // =====================================================
    // LOAD HOSPITAL MERCHANT SETTINGS
    // =====================================================

    private async Task<HospitalMerchantSetting>
        LoadHospitalMerchantAsync(
            int hospitalId,
            CancellationToken ct = default)
    {
        ValidateHospitalId(hospitalId);

        var merchant =
            await _db.HospitalMerchantSettings
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.HospitalId == hospitalId,
                    ct);

        if (merchant == null)
        {
            throw new InvalidOperationException(
                "Hospital Cashfree merchant is not configured.");
        }

        ValidateMerchant(
            merchant.Provider,
            merchant.Mode,
            merchant.IsEnabled,
            merchant.IsCredentialVerified,
            merchant.KycStatus,
            merchant.ProviderMerchantAccountId);

        return merchant;
    }

    // =====================================================
    // CMS SUBSCRIPTION MERCHANT
    //
    // CMS owner merchant receives subscription payments
    // from hospitals and clinic administrators.
    // =====================================================

    public async Task<CmsOwnerMerchantSetting>
        GetSubscriptionMerchantAsync(
            CancellationToken ct = default)
    {
        var merchant =
            await LoadSubscriptionMerchantAsync(ct);

        await GetActiveCredentialAsync(
            CashfreeMerchantCredential.MerchantTypeCms,
            null,
            merchant.Mode,
            ct);

        return merchant;
    }

    // =====================================================
    // CMS SUBSCRIPTION CASHFREE CREDENTIAL
    // =====================================================

    public async Task<CashfreeMerchantCredential>
        GetSubscriptionCredentialAsync(
            CancellationToken ct = default)
    {
        var merchant =
            await LoadSubscriptionMerchantAsync(ct);

        return await GetActiveCredentialAsync(
            CashfreeMerchantCredential.MerchantTypeCms,
            null,
            merchant.Mode,
            ct);
    }

    // =====================================================
    // CMS SUBSCRIPTION MERCHANT CONTEXT
    //
    // Returns merchant settings and matching credentials
    // together, avoiding unnecessary repeated queries.
    // =====================================================

    public async Task<(
        CmsOwnerMerchantSetting Merchant,
        CashfreeMerchantCredential Credential)>
        GetSubscriptionMerchantContextAsync(
            CancellationToken ct = default)
    {
        var merchant =
            await LoadSubscriptionMerchantAsync(ct);

        var credential =
            await GetActiveCredentialAsync(
                CashfreeMerchantCredential.MerchantTypeCms,
                null,
                merchant.Mode,
                ct);

        return (merchant, credential);
    }

    // =====================================================
    // HOSPITAL BILLING MERCHANT
    //
    // Hospital patient payments must use the hospital's
    // own merchant account.
    // =====================================================

    public async Task<HospitalMerchantSetting>
        GetHospitalBillingMerchantAsync(
            int hospitalId,
            CancellationToken ct = default)
    {
        var merchant =
            await LoadHospitalMerchantAsync(
                hospitalId,
                ct);

        await GetActiveCredentialAsync(
            CashfreeMerchantCredential.MerchantTypeHospital,
            hospitalId,
            merchant.Mode,
            ct);

        return merchant;
    }

    // =====================================================
    // HOSPITAL CASHFREE CREDENTIAL
    // =====================================================

    public async Task<CashfreeMerchantCredential>
        GetHospitalCredentialAsync(
            int hospitalId,
            CancellationToken ct = default)
    {
        var merchant =
            await LoadHospitalMerchantAsync(
                hospitalId,
                ct);

        return await GetActiveCredentialAsync(
            CashfreeMerchantCredential.MerchantTypeHospital,
            hospitalId,
            merchant.Mode,
            ct);
    }

    // =====================================================
    // HOSPITAL MERCHANT CONTEXT
    //
    // Used by patient billing, payment orders,
    // QR payments and payment links.
    // =====================================================

    public async Task<(
        HospitalMerchantSetting Merchant,
        CashfreeMerchantCredential Credential)>
        GetHospitalMerchantContextAsync(
            int hospitalId,
            CancellationToken ct = default)
    {
        var merchant =
            await LoadHospitalMerchantAsync(
                hospitalId,
                ct);

        var credential =
            await GetActiveCredentialAsync(
                CashfreeMerchantCredential.MerchantTypeHospital,
                hospitalId,
                merchant.Mode,
                ct);

        return (merchant, credential);
    }

    // =====================================================
    // VALIDATE BRANCH OWNERSHIP
    // =====================================================

    private async Task ValidateBranchAsync(
        int hospitalId,
        int branchId,
        CancellationToken ct = default)
    {
        ValidateHospitalId(hospitalId);

        if (branchId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(branchId),
                "Valid BranchId is required.");
        }

        var branchExists =
            await _db.Branches
                .AsNoTracking()
                .AnyAsync(
                    x => x.Id == branchId &&
                         x.HospitalId == hospitalId,
                    ct);

        if (!branchExists)
        {
            throw new InvalidOperationException(
                "Branch does not belong to the specified hospital.");
        }
    }

    // =====================================================
    // BRANCH BILLING MERCHANT
    //
    // All branches inherit the parent hospital's
    // Cashfree merchant configuration.
    //
    // No separate branch credentials are required.
    // =====================================================

    public async Task<HospitalMerchantSetting>
        GetBranchBillingMerchantAsync(
            int hospitalId,
            int branchId,
            CancellationToken ct = default)
    {
        await ValidateBranchAsync(
            hospitalId,
            branchId,
            ct);

        return await GetHospitalBillingMerchantAsync(
            hospitalId,
            ct);
    }

    // =====================================================
    // BRANCH CASHFREE CREDENTIAL
    // =====================================================

    public async Task<CashfreeMerchantCredential>
        GetBranchCredentialAsync(
            int hospitalId,
            int branchId,
            CancellationToken ct = default)
    {
        await ValidateBranchAsync(
            hospitalId,
            branchId,
            ct);

        return await GetHospitalCredentialAsync(
            hospitalId,
            ct);
    }

    // =====================================================
    // BRANCH MERCHANT CONTEXT
    // =====================================================

    public async Task<(
        HospitalMerchantSetting Merchant,
        CashfreeMerchantCredential Credential)>
        GetBranchMerchantContextAsync(
            int hospitalId,
            int branchId,
            CancellationToken ct = default)
    {
        await ValidateBranchAsync(
            hospitalId,
            branchId,
            ct);

        return await GetHospitalMerchantContextAsync(
            hospitalId,
            ct);
    }

    // =====================================================
    // VALIDATE APPOINTMENT OWNERSHIP
    // =====================================================

    private async Task ValidateAppointmentAsync(
        int hospitalId,
        int appointmentId,
        CancellationToken ct = default)
    {
        ValidateHospitalId(hospitalId);

        if (appointmentId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(appointmentId),
                "Valid AppointmentId is required.");
        }

        var appointmentExists =
            await _db.Appointments
                .AsNoTracking()
                .AnyAsync(
                    x => x.Id == appointmentId &&
                         x.HospitalId == hospitalId,
                    ct);

        if (!appointmentExists)
        {
            throw new InvalidOperationException(
                "Appointment does not belong to the hospital.");
        }
    }

    // =====================================================
    // APPOINTMENT PAYMENT MERCHANT
    // =====================================================

    public async Task<HospitalMerchantSetting>
        GetAppointmentMerchantAsync(
            int hospitalId,
            int appointmentId,
            CancellationToken ct = default)
    {
        await ValidateAppointmentAsync(
            hospitalId,
            appointmentId,
            ct);

        return await GetHospitalBillingMerchantAsync(
            hospitalId,
            ct);
    }

    // =====================================================
    // APPOINTMENT CASHFREE CREDENTIAL
    // =====================================================

    public async Task<CashfreeMerchantCredential>
        GetAppointmentCredentialAsync(
            int hospitalId,
            int appointmentId,
            CancellationToken ct = default)
    {
        await ValidateAppointmentAsync(
            hospitalId,
            appointmentId,
            ct);

        return await GetHospitalCredentialAsync(
            hospitalId,
            ct);
    }

    // =====================================================
    // APPOINTMENT MERCHANT CONTEXT
    // =====================================================

    public async Task<(
        HospitalMerchantSetting Merchant,
        CashfreeMerchantCredential Credential)>
        GetAppointmentMerchantContextAsync(
            int hospitalId,
            int appointmentId,
            CancellationToken ct = default)
    {
        await ValidateAppointmentAsync(
            hospitalId,
            appointmentId,
            ct);

        return await GetHospitalMerchantContextAsync(
            hospitalId,
            ct);
    }

    // =====================================================
    // HISTORICAL CASHFREE PAYMENT CREDENTIAL
    //
    // Used for:
    //
    // 1. Existing payment verification.
    // 2. Full and partial refunds.
    // 3. Payment recovery.
    // 4. Settlement reconciliation.
    // 5. Dispute reconciliation.
    //
    // Historical payments must use the original
    // credential version stored with the transaction.
    //
    // Do not substitute the current active credential.
    // =====================================================

    public async Task<CashfreeMerchantCredential>
        GetHistoricalCredentialAsync(
            int credentialId,
            string merchantType,
            int? hospitalId,
            string mode,
            CancellationToken ct = default)
    {
        if (credentialId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(credentialId),
                "Valid credential ID is required.");
        }

        ValidateMode(mode);

        ValidateMerchantScope(
            merchantType,
            hospitalId);

        // Match the credential ID, owner and environment
        // directly in the database query.

        var credential =
            await _db.CashfreeMerchantCredentials
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.Id == credentialId &&
                         x.Provider == SupportedProvider &&
                         x.MerchantType == merchantType &&
                         x.HospitalId == hospitalId &&
                         x.Mode == mode,
                    ct);

        if (credential == null ||
            !credential.IsVerified ||
            !credential.HasStoredCredentials() ||
            !credential.MatchesHistoricalPayment(
                merchantType,
                hospitalId,
                mode))
        {
            throw new InvalidOperationException(
                "Matching historical Cashfree credential " +
                "was not found.");
        }

        // An inactive or retired credential may still
        // be needed for an existing transaction.
        //
        // Do not require IsActive here.
        //
        // Whether Cashfree still accepts this credential
        // must be established through the gateway API.

        return credential;
    }

    // =====================================================
    // HISTORICAL CMS OWNER CREDENTIAL
    // =====================================================

    public async Task<CashfreeMerchantCredential>
        GetHistoricalSubscriptionCredentialAsync(
            int credentialId,
            string mode,
            CancellationToken ct = default)
    {
        return await GetHistoricalCredentialAsync(
            credentialId,
            CashfreeMerchantCredential.MerchantTypeCms,
            null,
            mode,
            ct);
    }

    // =====================================================
    // HISTORICAL HOSPITAL CREDENTIAL
    // =====================================================

    public async Task<CashfreeMerchantCredential>
        GetHistoricalHospitalCredentialAsync(
            int hospitalId,
            int credentialId,
            string mode,
            CancellationToken ct = default)
    {
        ValidateHospitalId(hospitalId);

        return await GetHistoricalCredentialAsync(
            credentialId,
            CashfreeMerchantCredential.MerchantTypeHospital,
            hospitalId,
            mode,
            ct);
    }
}