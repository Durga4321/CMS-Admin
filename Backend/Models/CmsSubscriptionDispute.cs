using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

public sealed class CmsSubscriptionDispute
{
    // =====================================================
    // DISPUTE STATUS CONSTANTS
    // =====================================================

    public const string StatusCreated = "Created";
    public const string StatusOpen = "Open";
    public const string StatusUnderReview = "UnderReview";
    public const string StatusEvidenceRequired = "EvidenceRequired";
    public const string StatusEvidenceSubmitted = "EvidenceSubmitted";
    public const string StatusContested = "Contested";
    public const string StatusAccepted = "Accepted";
    public const string StatusWon = "Won";
    public const string StatusLost = "Lost";
    public const string StatusClosed = "Closed";
    public const string StatusReviewRequired = "ReviewRequired";

    // =====================================================
    // EXISTING DISPUTE INFORMATION
    // =====================================================

    public long Id { get; set; }

    public int SubscriptionPurchaseId { get; set; }

    [Required, MaxLength(150)]
    public string GatewayDisputeId { get; set; } = "";

    [Required, MaxLength(150)]
    public string GatewayPaymentId { get; set; } = "";

    [Required, MaxLength(20)]
    public string Mode { get; set; } = "Test";

    public decimal Amount { get; set; }

    [MaxLength(10)]
    public string Currency { get; set; } = "INR";

    [MaxLength(300)]
    public string? Reason { get; set; }

    [Required, MaxLength(40)]
    public string Status { get; set; } = StatusCreated;

    public DateTime? EvidenceDueBy { get; set; }

    public string PayloadJson { get; set; } = "";

    [Required]
    public string EvidenceDocumentIdsJson { get; set; } = "[]";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ClosedAt { get; set; }

    // =====================================================
    // CASHFREE PROVIDER INFORMATION
    // =====================================================

    // Nullable to preserve historical Razorpay disputes.
    // Do not automatically relabel old disputes as Cashfree.

    [MaxLength(30)]
    public string? Provider { get; set; }

    // Original CMS owner credential used for the
    // subscription payment.

    public int? CashfreeCredentialId { get; set; }

    [MaxLength(150)]
    public string? GatewayOrderId { get; set; }

    [MaxLength(150)]
    public string? ProviderMerchantAccountId { get; set; }

    [MaxLength(100)]
    public string? GatewayStatus { get; set; }

    [MaxLength(100)]
    public string? GatewayReasonCode { get; set; }

    [MaxLength(100)]
    public string? GatewayDisputeType { get; set; }

    [MaxLength(30)]
    public string? GatewayApiVersion { get; set; }

    // =====================================================
    // ORIGINAL SUBSCRIPTION PAYMENT
    // =====================================================

    public decimal? OriginalPaymentAmount { get; set; }

    public bool OriginalPaymentVerified { get; set; }

    public DateTime? OriginalPaymentVerifiedAtUtc { get; set; }

    public bool MerchantIdentityVerified { get; set; }

    public DateTime? MerchantIdentityVerifiedAtUtc { get; set; }

    // =====================================================
    // GATEWAY DISPUTE VERIFICATION
    // =====================================================

    public bool GatewayDisputeVerified { get; set; }

    public DateTime? GatewayDisputeVerifiedAtUtc { get; set; }

    public DateTime? LastGatewayCheckAtUtc { get; set; }

    public DateTime? LastGatewayStatusChangedAtUtc { get; set; }

    [MaxLength(100)]
    public string? GatewayVerificationStatus { get; set; }

    [MaxLength(1000)]
    public string? GatewayVerificationNotes { get; set; }

    [MaxLength(64)]
    public string? GatewayEvidenceHash { get; set; }

    // =====================================================
    // DISPUTE TIMESTAMPS
    // =====================================================

    public DateTime? GatewayCreatedAtUtc { get; set; }

    public DateTime? GatewayUpdatedAtUtc { get; set; }

    public DateTime? GatewayClosedAtUtc { get; set; }

    public DateTime? AcceptedAtUtc { get; set; }

    public DateTime? ContestedAtUtc { get; set; }

    public DateTime? EvidenceSubmittedAtUtc { get; set; }

    // =====================================================
    // EVIDENCE SUBMISSION
    // =====================================================

    [MaxLength(100)]
    public string? EvidenceType { get; set; }

    [MaxLength(150)]
    public string? GatewayEvidenceReference { get; set; }

    [MaxLength(40)]
    public string? EvidenceSubmissionStatus { get; set; }

    public bool EvidenceSubmissionVerified { get; set; }

    public DateTime? EvidenceSubmissionVerifiedAtUtc { get; set; }

    // =====================================================
    // ACCEPTANCE AND CONTEST VERIFICATION
    // =====================================================

    public bool GatewayAcceptanceVerified { get; set; }

    public DateTime? GatewayAcceptanceVerifiedAtUtc { get; set; }

    public bool GatewayContestVerified { get; set; }

    public DateTime? GatewayContestVerifiedAtUtc { get; set; }

    // =====================================================
    // DISPUTE ACTION TRACKING
    // =====================================================

    [MaxLength(40)]
    public string? LastRequestedAction { get; set; }

    [MaxLength(40)]
    public string? LastActionStatus { get; set; }

    [MaxLength(100)]
    public string? LastActionIdempotencyKey { get; set; }

    [MaxLength(64)]
    public string? LastActionRequestFingerprint { get; set; }

    public Guid? LastGatewayIdempotencyKey { get; set; }

    public int? LastActionRequestedByUserId { get; set; }

    public DateTime? LastActionRequestedAtUtc { get; set; }

    public DateTime? LastActionCompletedAtUtc { get; set; }

    public DateTime? LastActionVerifiedAtUtc { get; set; }

    [MaxLength(1000)]
    public string? LastActionError { get; set; }

    public int ActionAttemptCount { get; set; }

    // =====================================================
    // CHARGEBACK FINANCIAL INFORMATION
    // =====================================================

    // Dispute status alone must never establish
    // a financial debit or reversal.

    public decimal? ChargebackAmount { get; set; }

    public decimal? ReversedAmount { get; set; }

    public decimal? DisputeFeeAmount { get; set; }

    public decimal? DisputeTaxAmount { get; set; }

    public decimal? ReversedFeeAmount { get; set; }

    public decimal? ReversedTaxAmount { get; set; }

    public bool ChargebackDebitVerified { get; set; }

    public DateTime? ChargebackDebitVerifiedAtUtc { get; set; }

    public bool ChargebackReversalVerified { get; set; }

    public DateTime? ChargebackReversalVerifiedAtUtc { get; set; }

    // =====================================================
    // FINANCIAL POSTING TRACKING
    // =====================================================

    public bool FinancialImpactApplied { get; set; }

    public decimal? FinancialImpactAmount { get; set; }

    public DateTime? FinancialImpactAppliedAtUtc { get; set; }

    public bool FinancialReversalApplied { get; set; }

    public decimal? FinancialReversalAmount { get; set; }

    public DateTime? FinancialReversalAppliedAtUtc { get; set; }

    // =====================================================
    // SETTLEMENT RECONCILIATION
    // =====================================================

    [MaxLength(150)]
    public string? GatewaySettlementId { get; set; }

    [MaxLength(150)]
    public string? GatewayReversalSettlementId { get; set; }

    [MaxLength(150)]
    public string? GatewayDebitEventId { get; set; }

    [MaxLength(150)]
    public string? GatewayReversalEventId { get; set; }

    [Required, MaxLength(30)]
    public string SettlementReconciliationStatus { get; set; }
        = "Pending";

    public DateTime? SettlementReconciledAtUtc { get; set; }

    [MaxLength(1000)]
    public string? SettlementReconciliationNotes { get; set; }

    // =====================================================
    // RECONCILIATION AND RETRY TRACKING
    // =====================================================

    public int ReconciliationAttemptCount { get; set; }

    public DateTime? LastReconciliationAttemptAtUtc { get; set; }

    public DateTime? NextReconciliationAtUtc { get; set; }

    public bool RetryDisabled { get; set; }

    [MaxLength(100)]
    public string? LastErrorCode { get; set; }

    [MaxLength(1000)]
    public string? LastErrorMessage { get; set; }

    public DateTime? LastErrorAtUtc { get; set; }

    // =====================================================
    // MANUAL REVIEW
    // =====================================================

    public bool RequiresManualReview { get; set; }

    public int? ReviewedByUserId { get; set; }

    public DateTime? ReviewedAtUtc { get; set; }

    [MaxLength(1000)]
    public string? ReviewNotes { get; set; }

    // =====================================================
    // CONCURRENCY PROTECTION
    // =====================================================

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    // =====================================================
    // COMPUTED PROPERTIES
    // These properties are not stored in SQL Server.
    // =====================================================

    [NotMapped]
    public bool IsCashfreeDispute =>
        string.Equals(
            Provider,
            "Cashfree",
            StringComparison.Ordinal);

    [NotMapped]
    public bool HasPinnedCredential =>
        CashfreeCredentialId.HasValue &&
        CashfreeCredentialId.Value > 0;

    [NotMapped]
    public bool IsClosed =>
        ClosedAt.HasValue ||
        Status is StatusWon or StatusLost or StatusClosed;

    [NotMapped]
    public bool IsEvidenceDeadlineExpired =>
        EvidenceDueBy.HasValue &&
        EvidenceDueBy.Value <= DateTime.UtcNow;

    [NotMapped]
    public bool IsActionPending =>
        LastActionStatus is
            "Requested" or
            "Processing" or
            "Submitted" or
            "Unknown" or
            "ReviewRequired";

    [NotMapped]
    public bool HasVerifiedMerchantIdentity =>
        IsCashfreeDispute &&
        HasPinnedCredential &&
        SubscriptionPurchaseId > 0 &&
        Mode is ("Test" or "Live") &&
        MerchantIdentityVerified &&
        MerchantIdentityVerifiedAtUtc.HasValue &&
        OriginalPaymentVerified &&
        OriginalPaymentVerifiedAtUtc.HasValue &&
        OriginalPaymentAmount.HasValue &&
        OriginalPaymentAmount.Value > 0m &&
        Amount > 0m &&
        Amount <= OriginalPaymentAmount.Value &&
        decimal.Round(Amount, 2) == Amount &&
        Currency == "INR" &&
        !string.IsNullOrWhiteSpace(GatewayOrderId) &&
        !string.IsNullOrWhiteSpace(GatewayPaymentId);

    [NotMapped]
    public bool HasVerifiedDisputeEvidence =>
        HasVerifiedMerchantIdentity &&
        GatewayDisputeVerified &&
        GatewayDisputeVerifiedAtUtc.HasValue &&
        !string.IsNullOrWhiteSpace(GatewayDisputeId) &&
        !string.IsNullOrWhiteSpace(GatewayStatus);

    // =====================================================
    // LOCAL ACTION ELIGIBILITY
    //
    // These properties do not authorize a Cashfree
    // API mutation. The service must independently
    // verify gateway eligibility and reserve the action.
    // =====================================================

    [NotMapped]
    public bool CanAccept =>
        HasVerifiedDisputeEvidence &&
        !IsClosed &&
        !RequiresManualReview &&
        !IsActionPending &&
        !IsEvidenceDeadlineExpired &&
        !GatewayAcceptanceVerified &&
        !GatewayContestVerified &&
        Status is
            (StatusOpen or
             StatusCreated or
             StatusEvidenceRequired);

    [NotMapped]
    public bool CanContest =>
        HasVerifiedDisputeEvidence &&
        !IsClosed &&
        !RequiresManualReview &&
        !IsActionPending &&
        !GatewayAcceptanceVerified &&
        !GatewayContestVerified &&
        EvidenceDueBy.HasValue &&
        !IsEvidenceDeadlineExpired &&
        Status is
            (StatusOpen or
             StatusEvidenceRequired or
             StatusEvidenceSubmitted);

    [NotMapped]
    public bool CanSubmitEvidence =>
        HasVerifiedDisputeEvidence &&
        !IsClosed &&
        !RequiresManualReview &&
        !IsActionPending &&
        !GatewayAcceptanceVerified &&
        !GatewayContestVerified &&
        EvidenceDueBy.HasValue &&
        !IsEvidenceDeadlineExpired &&
        Status is
            (StatusOpen or
             StatusEvidenceRequired);

    [NotMapped]
    public bool HasConfirmedAcceptance =>
        HasVerifiedDisputeEvidence &&
        GatewayAcceptanceVerified &&
        GatewayAcceptanceVerifiedAtUtc.HasValue;

    [NotMapped]
    public bool HasConfirmedContest =>
        HasVerifiedDisputeEvidence &&
        GatewayContestVerified &&
        GatewayContestVerifiedAtUtc.HasValue;

    [NotMapped]
    public bool HasConfirmedEvidenceSubmission =>
        HasVerifiedDisputeEvidence &&
        EvidenceSubmissionVerified &&
        EvidenceSubmissionVerifiedAtUtc.HasValue &&
        !string.IsNullOrWhiteSpace(GatewayEvidenceReference);

    // =====================================================
    // FINANCIAL EVIDENCE HELPERS
    // =====================================================

    [NotMapped]
    public bool HasVerifiedChargebackDebit =>
        HasVerifiedDisputeEvidence &&
        ChargebackDebitVerified &&
        ChargebackDebitVerifiedAtUtc.HasValue &&
        ChargebackAmount.HasValue &&
        ChargebackAmount.Value > 0m &&
        ChargebackAmount.Value <= Amount &&
        decimal.Round(ChargebackAmount.Value, 2) ==
            ChargebackAmount.Value &&
        !string.IsNullOrWhiteSpace(GatewaySettlementId) &&
        !string.IsNullOrWhiteSpace(GatewayDebitEventId);

    [NotMapped]
    public bool HasVerifiedChargebackReversal =>
        HasVerifiedChargebackDebit &&
        ChargebackReversalVerified &&
        ChargebackReversalVerifiedAtUtc.HasValue &&
        ReversedAmount.HasValue &&
        ReversedAmount.Value > 0m &&
        ReversedAmount.Value <= ChargebackAmount!.Value &&
        decimal.Round(ReversedAmount.Value, 2) ==
            ReversedAmount.Value &&
        !string.IsNullOrWhiteSpace(GatewayReversalSettlementId) &&
        !string.IsNullOrWhiteSpace(GatewayReversalEventId) &&
        !string.Equals(
            GatewayDebitEventId,
            GatewayReversalEventId,
            StringComparison.Ordinal);

    [NotMapped]
    public bool NeedsAttention =>
        RequiresManualReview ||
        Status == StatusReviewRequired ||
        IsActionPending ||
        (IsCashfreeDispute && !HasVerifiedDisputeEvidence) ||
        (!IsClosed && IsEvidenceDeadlineExpired) ||
        (FinancialImpactApplied && !HasVerifiedChargebackDebit) ||
        (FinancialReversalApplied &&
         !HasVerifiedChargebackReversal);
}