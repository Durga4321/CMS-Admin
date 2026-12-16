using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

public sealed class HospitalPaymentWebhookEvent
{
    // =====================================================
    // WEBHOOK PROCESSING STATUS
    // =====================================================

    public const string StatusReceived = "Received";

    public const string StatusProcessing = "Processing";

    public const string StatusProcessed = "Processed";

    public const string StatusFailed = "Failed";

    public const string StatusReconciliationPending =
        "ReconciliationPending";

    public const string StatusReviewRequired =
        "ReviewRequired";

    public const string StatusIgnored = "Ignored";

    // =====================================================
    // WEBHOOK CATEGORY
    // =====================================================

    public const string CategoryPayment = "Payment";

    public const string CategoryQr = "QR";

    public const string CategoryPaymentLink = "PaymentLink";

    public const string CategoryRefund = "Refund";

    public const string CategoryDispute = "Dispute";

    public const string CategorySettlement = "Settlement";

    public const string CategoryUnknown = "Unknown";

    // =====================================================
    // PRIMARY KEY
    // =====================================================

    public long Id { get; set; }

    // =====================================================
    // WEBHOOK EVENT IDENTITY
    // =====================================================

    [Required]
    [MaxLength(150)]
    public string EventId { get; set; } = "";

    [Required]
    [MaxLength(100)]
    public string EventType { get; set; } = "";

    [MaxLength(50)]
    public string? EventCategory { get; set; }

    // =====================================================
    // PAYMENT PROVIDER
    //
    // Nullable to preserve historical webhook records.
    // New Cashfree events must explicitly set Provider.
    // =====================================================

    [MaxLength(30)]
    public string? Provider { get; set; }

    [MaxLength(30)]
    public string? ApiVersion { get; set; }

    // =====================================================
    // HOSPITAL AND BRANCH OWNERSHIP
    // =====================================================

    public int HospitalId { get; set; }

    public int? BranchId { get; set; }

    public int? BillingId { get; set; }

    // =====================================================
    // ORIGINAL MERCHANT CREDENTIAL
    //
    // Webhooks must be verified using the merchant
    // associated with the original gateway transaction.
    // =====================================================

    public int? CashfreeCredentialId { get; set; }

    [Required]
    [MaxLength(20)]
    public string Mode { get; set; } = "Test";

    // =====================================================
    // GATEWAY ORDER AND PAYMENT IDENTIFIERS
    // =====================================================

    [MaxLength(150)]
    public string? GatewayOrderId { get; set; }

    [MaxLength(150)]
    public string? CfOrderId { get; set; }

    [MaxLength(150)]
    public string? GatewayPaymentId { get; set; }

    // =====================================================
    // PAYMENT LINK IDENTIFIERS
    // =====================================================

    [MaxLength(150)]
    public string? GatewayLinkId { get; set; }

    [MaxLength(150)]
    public string? CfLinkId { get; set; }

    // =====================================================
    // QR IDENTIFIERS
    // =====================================================

    [MaxLength(150)]
    public string? GatewayQrId { get; set; }

    // =====================================================
    // REFUND IDENTIFIERS
    // =====================================================

    [MaxLength(150)]
    public string? GatewayRefundId { get; set; }

    [MaxLength(150)]
    public string? CfRefundId { get; set; }

    // =====================================================
    // DISPUTE AND CHARGEBACK IDENTIFIERS
    // =====================================================

    [MaxLength(150)]
    public string? GatewayDisputeId { get; set; }

    [MaxLength(150)]
    public string? GatewayChargebackId { get; set; }

    // =====================================================
    // SETTLEMENT IDENTIFIERS
    // =====================================================

    [MaxLength(150)]
    public string? GatewaySettlementId { get; set; }

    // =====================================================
    // LOCAL DATABASE RECORD MAPPING
    // =====================================================

    public long? HospitalPaymentOrderId { get; set; }

    public long? HospitalPaymentTransactionId { get; set; }

    public long? HospitalPaymentQrId { get; set; }

    public long? HospitalPaymentLinkId { get; set; }

    public long? HospitalPaymentRefundId { get; set; }

    public long? HospitalPaymentDisputeId { get; set; }

    public long? HospitalSettlementRecordId { get; set; }

    // =====================================================
    // FINANCIAL EVENT DETAILS
    //
    // Informational values only.
    // Never treat webhook amount as verified financial
    // evidence without independent gateway reconciliation.
    // =====================================================

    public decimal? Amount { get; set; }

    [MaxLength(10)]
    public string? Currency { get; set; }

    [MaxLength(100)]
    public string? GatewayStatus { get; set; }

    // =====================================================
    // WEBHOOK SIGNATURE VERIFICATION
    // =====================================================

    public bool SignatureVerified { get; set; }

    public DateTime? SignatureVerifiedAtUtc { get; set; }

    [MaxLength(100)]
    public string? WebhookTimestamp { get; set; }

    public DateTime? GatewayEventAtUtc { get; set; }

    // =====================================================
    // DUPLICATE EVENT PROTECTION
    //
    // SHA-256 hash calculated from the original request
    // bytes before sanitization or JSON transformation.
    //
    // Hash alone does not identify every logical duplicate.
    // =====================================================

    [MaxLength(64)]
    public string? PayloadHash { get; set; }

    [MaxLength(64)]
    public string? DeduplicationKey { get; set; }

    public int DuplicateDeliveryCount { get; set; }

    public DateTime? LastDuplicateReceivedAtUtc
    {
        get;
        set;
    }

    public DateTime? LastReceivedAtUtc { get; set; }

    // =====================================================
    // PROCESSING STATUS
    // =====================================================

    [Required]
    [MaxLength(30)]
    public string ProcessingStatus { get; set; }
        = StatusReceived;

    public int ProcessingAttemptCount { get; set; }

    public DateTime? ProcessingStartedAtUtc { get; set; }

    public DateTime? LastProcessingAttemptAtUtc
    {
        get;
        set;
    }

    // =====================================================
    // CONCURRENT PROCESSING PROTECTION
    //
    // The processing service must acquire the lease
    // atomically before performing any financial work.
    // =====================================================

    public Guid? ProcessingToken { get; set; }

    public DateTime? ProcessingLeaseExpiresAtUtc
    {
        get;
        set;
    }

    // =====================================================
    // AUTOMATIC RETRY AND RECOVERY
    // =====================================================

    public int RetryCount { get; set; }

    public DateTime? LastRetryAtUtc { get; set; }

    public DateTime? NextRetryAtUtc { get; set; }

    public bool RequiresManualReview { get; set; }

    public bool RetryDisabled { get; set; }

    // =====================================================
    // GATEWAY RECONCILIATION
    // =====================================================

    public bool GatewayVerified { get; set; }

    public DateTime? GatewayVerifiedAtUtc { get; set; }

    public DateTime? LastReconciliationAttemptAtUtc
    {
        get;
        set;
    }

    public DateTime? ReconciledAtUtc { get; set; }

    [MaxLength(1000)]
    public string? ReconciliationNotes { get; set; }

    // =====================================================
    // FINANCIAL PROCESSING TRACKING
    //
    // These fields record processing outcomes.
    // Actual financial changes must be protected by
    // transactional locks and unique ledger constraints.
    // =====================================================

    public bool FinancialImpactApplied { get; set; }

    public DateTime? FinancialImpactAppliedAtUtc
    {
        get;
        set;
    }

    // =====================================================
    // WEBHOOK PROCESSING ERRORS
    // =====================================================

    [MaxLength(100)]
    public string? LastErrorCode { get; set; }

    [MaxLength(1000)]
    public string? LastError { get; set; }

    public DateTime? LastErrorAtUtc { get; set; }

    // =====================================================
    // WEBHOOK PAYLOAD
    //
    // Preserve existing field for database compatibility.
    // New events should store only necessary, sanitized
    // information. Never store merchant secrets, full card
    // details or unnecessary patient information.
    // =====================================================

    [Required]
    public string PayloadJson { get; set; } = "";

    public bool PayloadSanitized { get; set; }

    // =====================================================
    // MANUAL REVIEW
    // =====================================================

    public int? ReviewedByUserId { get; set; }

    public DateTime? ReviewedAtUtc { get; set; }

    [MaxLength(1000)]
    public string? ReviewNotes { get; set; }

    // =====================================================
    // TIMESTAMPS
    //
    // Preserve existing property names.
    // =====================================================

    public DateTime ReceivedAt { get; set; }
        = DateTime.UtcNow;

    public DateTime? ProcessedAt { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    // =====================================================
    // COMPUTED PROPERTIES
    //
    // Not stored in the database.
    // =====================================================

    [NotMapped]
    public bool IsProcessed =>
        ProcessingStatus == StatusProcessed;

    [NotMapped]
    public bool IsProcessing =>
        ProcessingStatus == StatusProcessing;

    [NotMapped]
    public bool IsFailed =>
        ProcessingStatus == StatusFailed;

    [NotMapped]
    public bool IsDisputeEvent =>
        EventCategory == CategoryDispute;

    [NotMapped]
    public bool IsRefundEvent =>
        EventCategory == CategoryRefund;

    [NotMapped]
    public bool HasActiveProcessingLease =>
        ProcessingToken.HasValue &&
        ProcessingLeaseExpiresAtUtc.HasValue &&
        ProcessingLeaseExpiresAtUtc.Value >
            DateTime.UtcNow;

    [NotMapped]
    public bool CanRetry =>
        Provider == "Cashfree" &&
        HospitalId > 0 &&
        CashfreeCredentialId is > 0 &&
        Mode is ("Test" or "Live") &&
        SignatureVerified &&
        !RequiresManualReview &&
        !RetryDisabled &&
        !HasActiveProcessingLease &&
        (
            ProcessingStatus is (
                StatusReceived or
                StatusFailed or
                StatusReconciliationPending)
            ||
            (
                ProcessingStatus == StatusProcessing &&
                ProcessingLeaseExpiresAtUtc.HasValue &&
                ProcessingLeaseExpiresAtUtc.Value <=
                    DateTime.UtcNow
            )
        ) &&
        (
            !NextRetryAtUtc.HasValue ||
            NextRetryAtUtc.Value <= DateTime.UtcNow
        );

    [NotMapped]
    public bool NeedsAttention =>
        RequiresManualReview ||
        ProcessingStatus == StatusReviewRequired ||
        ProcessingStatus == StatusFailed;
}