using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

public sealed class PatientAppointmentPayment
{
    public const string StatusCreating = "Creating";
    public const string StatusPending = "Pending";
    public const string StatusCaptured = "Captured";
    public const string StatusFailed = "Failed";
    public const string StatusExpired = "Expired";
    public const string StatusReviewRequired = "ReviewRequired";

    public long Id { get; set; }

    public int AppointmentId { get; set; }
    public Appointment Appointment { get; set; } = null!;
    public int PatientId { get; set; }
    public int HospitalId { get; set; }

    // Nullable for historical payment attempts. Pin before creating new orders.
    public int? BranchId { get; set; }
    public int? BillingId { get; set; }
    public decimal Amount { get; set; }

    [Required, MaxLength(3)]
    public string Currency { get; set; } = "INR";

    [Required, MaxLength(20)]
    public string Mode { get; set; } = "Test";

    [Required, MaxLength(80)]
    public string LocalOrderId { get; set; } = Guid.NewGuid().ToString("N");

    // Legacy fields: retain until all callers and historical data are reviewed.
    [MaxLength(150)]
    public string? RazorpayOrderId { get; set; }
    [MaxLength(150)]
    public string? RazorpayPaymentId { get; set; }
    public int? RazorpayCredentialId { get; set; }

    // Do not automatically relabel old records as Cashfree.
    [MaxLength(30)]
    public string? Provider { get; set; }
    public int? CashfreeCredentialId { get; set; }
    [MaxLength(150)]
    public string? ProviderMerchantAccountId { get; set; }
    [MaxLength(150)]
    public string? GatewayOrderId { get; set; }
    [MaxLength(150)]
    public string? CfOrderId { get; set; }
    [MaxLength(150)]
    public string? GatewayPaymentId { get; set; }

    // Link to the existing hospital payment order and allocation pipeline.
    // Configure relationships after checking the actual principal key types.
    [MaxLength(80)]
    public string? HospitalLocalOrderId { get; set; }
    public long? HospitalPaymentTransactionId { get; set; }

    [Required, MaxLength(30)]
    public string Status { get; set; } = StatusCreating;
    [MaxLength(100)]
    public string? IdempotencyKey { get; set; }
    [MaxLength(64)]
    public string? RequestFingerprint { get; set; }
    public Guid? GatewayIdempotencyKey { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
    public DateTime? CapturedAt { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }

    // Gateway verification is separate from local billing allocation.
    [MaxLength(100)]
    public string? GatewayStatus { get; set; }
    public bool GatewayPaymentVerified { get; set; }
    public DateTime? GatewayPaymentVerifiedAtUtc { get; set; }
    public decimal? VerifiedPaymentAmount { get; set; }
    public bool MerchantIdentityVerified { get; set; }
    public DateTime? MerchantIdentityVerifiedAtUtc { get; set; }
    public bool AllocationCompleted { get; set; }
    public DateTime? AllocationCompletedAtUtc { get; set; }

    public int VerificationAttemptCount { get; set; }
    public DateTime? LastVerificationAttemptAtUtc { get; set; }
    public DateTime? NextVerificationAttemptAtUtc { get; set; }
    public bool RequiresManualReview { get; set; }
    public bool RetryDisabled { get; set; }
    [MaxLength(100)]
    public string? LastErrorCode { get; set; }
    [MaxLength(1000)]
    public string? LastErrorMessage { get; set; }
    [MaxLength(1000)]
    public string? ReviewNotes { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    [NotMapped]
    public bool IsCashfreePayment => string.Equals(Provider, "Cashfree", StringComparison.Ordinal);

    [NotMapped]
    public bool IsSandboxPayment => IsCashfreePayment && Mode == "Test";

    [NotMapped]
    public bool HasPinnedContext => IsCashfreePayment &&
        CashfreeCredentialId is > 0 && HospitalId > 0 && PatientId > 0 &&
        AppointmentId > 0 && BranchId is > 0 && BillingId is > 0 &&
        Mode is ("Test" or "Live") && Currency == "INR" && Amount > 0m &&
        decimal.Round(Amount, 2) == Amount;

    [NotMapped]
    public bool HasVerifiedCapture => HasPinnedContext &&
        GatewayPaymentVerified && GatewayPaymentVerifiedAtUtc.HasValue &&
        MerchantIdentityVerified && MerchantIdentityVerifiedAtUtc.HasValue &&
        CapturedAt.HasValue && VerifiedPaymentAmount == Amount &&
        !string.IsNullOrWhiteSpace(GatewayOrderId) &&
        !string.IsNullOrWhiteSpace(GatewayPaymentId);

    // Describes persisted allocation evidence, not authorization to allocate.
    // The service must independently verify the gateway, linked ledger and
    // database isolation before setting AllocationCompleted in either mode.
    [NotMapped]
    public bool HasConfirmedAllocation => HasVerifiedCapture &&
        Status == StatusCaptured && GatewayStatus == "SUCCESS" &&
        AllocationCompleted && AllocationCompletedAtUtc.HasValue &&
        HospitalPaymentTransactionId is > 0 && !RequiresManualReview &&
        !string.IsNullOrWhiteSpace(HospitalLocalOrderId) &&
        string.Equals(LocalOrderId, HospitalLocalOrderId, StringComparison.Ordinal);

    // Sandbox allocation is valid only in an isolated test financial context.
    [NotMapped]
    public bool HasConfirmedTestAllocation => Mode == "Test" && HasConfirmedAllocation;

    // Preserve the original public property for live-only consumers.
    // Never interpret sandbox allocation as receipt of real funds.
    [NotMapped]
    public bool HasConfirmedLiveAllocation => Mode == "Live" && HasConfirmedAllocation;
}
