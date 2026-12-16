using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

// Persistent dispute entity.
// Gateway actions and financial effects must be independently verified.
public sealed class HospitalPaymentDispute
{
    // =========================================================
    // DISPUTE STATUS CONSTANTS
    // =========================================================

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

    // =========================================================
    // ACTION STATUS CONSTANTS
    // =========================================================

    public const string ActionStatusRequested = "Requested";
    public const string ActionStatusProcessing = "Processing";
    public const string ActionStatusSubmitted = "Submitted";
    public const string ActionStatusConfirmed = "Confirmed";
    public const string ActionStatusFailed = "Failed";
    public const string ActionStatusBlocked = "Blocked";
    public const string ActionStatusUnknown = "Unknown";
    public const string ActionStatusReviewRequired = "ReviewRequired";

    public const string ActionAccept = "Accept";
    public const string ActionContest = "Contest";
    public const string ActionSubmitEvidence = "SubmitEvidence";

    // =========================================================
    // ORIGINAL DATABASE COLUMNS
    // =========================================================

    public long Id { get; set; }

    public int HospitalId { get; set; }

    public long HospitalPaymentTransactionId { get; set; }

    public HospitalPaymentTransaction Transaction { get; set; } = null!;

    [Required, MaxLength(150)]
    public string GatewayDisputeId { get; set; } = "";

    [Required, MaxLength(150)]
    public string GatewayPaymentId { get; set; } = "";

    public decimal Amount { get; set; }

    [Required, MaxLength(10)]
    public string Currency { get; set; } = "INR";

    [MaxLength(300)]
    public string? Reason { get; set; }

    [Required, MaxLength(40)]
    public string Status { get; set; } = StatusCreated;

    public DateTime? EvidenceDueBy { get; set; }

    [Required]
    public string PayloadJson { get; set; } = "{}";

    [Required]
    public string EvidenceDocumentIdsJson { get; set; } = "[]";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ClosedAt { get; set; }

    // =========================================================
    // ORIGINAL MERCHANT AND PAYMENT IDENTITY
    // =========================================================

    public int? BranchId { get; set; }

    public int? BillingId { get; set; }

    public long? HospitalPaymentOrderId { get; set; }

    public int? CashfreeCredentialId { get; set; }

    // =========================================================
    // CASHFREE GATEWAY DISPUTE DETAILS
    // =========================================================

    [MaxLength(30)]
    public string? Provider { get; set; }

    [MaxLength(20)]
    public string? Mode { get; set; }

    [MaxLength(150)]
    public string? GatewayOrderId { get; set; }

    [MaxLength(150)]
    public string? GatewayChargebackId { get; set; }

    [MaxLength(100)]
    public string? ReasonCode { get; set; }

    [MaxLength(1000)]
    public string? ReasonDescription { get; set; }

    [MaxLength(100)]
    public string? DisputeType { get; set; }

    [MaxLength(100)]
    public string? DisputeStage { get; set; }

    [MaxLength(100)]
    public string? GatewayStatus { get; set; }

    // =========================================================
    // GATEWAY VERIFICATION
    // =========================================================

    public bool GatewayDisputeVerified { get; set; }

    public DateTime? GatewayDisputeVerifiedAtUtc { get; set; }

    public DateTime? LastGatewayStatusChangedAtUtc { get; set; }

    [MaxLength(100)]
    public string? GatewayVerificationStatus { get; set; }

    [MaxLength(1000)]
    public string? GatewayVerificationNotes { get; set; }

    // =========================================================
    // EVIDENCE TRACKING
    // =========================================================

    public DateTime? EvidenceSubmittedAtUtc { get; set; }

    public int? EvidenceSubmittedByUserId { get; set; }

    [MaxLength(2000)]
    public string? EvidenceNotes { get; set; }

    public bool EvidenceSubmissionVerified { get; set; }

    public DateTime? EvidenceSubmissionVerifiedAtUtc { get; set; }

    [MaxLength(150)]
    public string? GatewayEvidenceReference { get; set; }

    [MaxLength(40)]
    public string? EvidenceSubmissionStatus { get; set; }

    // =========================================================
    // DISPUTE ACCEPTANCE
    // =========================================================

    public DateTime? AcceptedAtUtc { get; set; }

    public int? AcceptedByUserId { get; set; }

    [MaxLength(1000)]
    public string? AcceptanceReason { get; set; }

    public bool GatewayAcceptanceVerified { get; set; }

    public DateTime? GatewayAcceptanceVerifiedAtUtc { get; set; }

    // =========================================================
    // DISPUTE CONTEST
    // =========================================================

    public DateTime? ContestedAtUtc { get; set; }

    public int? ContestedByUserId { get; set; }

    [MaxLength(2000)]
    public string? ContestReason { get; set; }

    public bool GatewayContestVerified { get; set; }

    public DateTime? GatewayContestVerifiedAtUtc { get; set; }

    // =========================================================
    // LATEST ACTION SUMMARY
    // Retained for backward compatibility.
    // =========================================================

    [MaxLength(100)]
    public string? LastActionIdempotencyKey { get; set; }

    public Guid? LastGatewayActionIdempotencyKey { get; set; }

    [MaxLength(40)]
    public string? LastRequestedAction { get; set; }

    [MaxLength(40)]
    public string? LastActionStatus { get; set; }

    public DateTime? LastActionRequestedAtUtc { get; set; }

    public DateTime? LastActionCompletedAtUtc { get; set; }

    public int? LastActionRequestedByUserId { get; set; }

    public DateTime? LastActionVerifiedAtUtc { get; set; }

    [MaxLength(64)]
    public string? LastActionRequestFingerprint { get; set; }

    // =========================================================
    // DURABLE ACTION RECORDS
    // =========================================================

    public ICollection<HospitalPaymentDisputeAction> Actions
    { get; set; } = new List<HospitalPaymentDisputeAction>();

    // =========================================================
    // WEBHOOK TRACKING
    // =========================================================

    [MaxLength(150)]
    public string? LastWebhookEventId { get; set; }

    [MaxLength(100)]
    public string? LastWebhookEventType { get; set; }

    public DateTime? LastWebhookReceivedAtUtc { get; set; }

    public DateTime? LastGatewayEventAtUtc { get; set; }

    // =========================================================
    // FINANCIAL EVIDENCE
    // =========================================================

    public decimal? ChargebackAmount { get; set; }

    public decimal? ReversedAmount { get; set; }

    public decimal? DisputeFeeAmount { get; set; }

    public decimal? DisputeTaxAmount { get; set; }

    public bool FinancialImpactApplied { get; set; }

    public decimal? FinancialImpactAmount { get; set; }

    public DateTime? FinancialImpactAppliedAtUtc { get; set; }

    public bool FinancialReversalApplied { get; set; }

    public DateTime? FinancialReversalAppliedAtUtc { get; set; }

    // =========================================================
    // SETTLEMENT RECONCILIATION
    // =========================================================

    [MaxLength(150)]
    public string? GatewaySettlementId { get; set; }

    [MaxLength(150)]
    public string? GatewayReversalSettlementId { get; set; }

    public DateTime? SettlementReconciledAtUtc { get; set; }

    [MaxLength(1000)]
    public string? SettlementReconciliationNotes { get; set; }

    [Required, MaxLength(40)]
    public string SettlementReconciliationStatus
    { get; set; } = "Pending";

    // =========================================================
    // RECOVERY AND MANUAL REVIEW
    // =========================================================

    public int ReconciliationAttemptCount { get; set; }

    public DateTime? LastReconciliationAttemptAtUtc { get; set; }

    public DateTime? NextReconciliationAttemptAtUtc { get; set; }

    public DateTime? LastGatewayCheckAtUtc { get; set; }

    public DateTime? ReconciledAtUtc { get; set; }

    public bool RequiresManualReview { get; set; }

    [MaxLength(1000)]
    public string? ReconciliationNotes { get; set; }

    [MaxLength(100)]
    public string? FailureCode { get; set; }

    [MaxLength(1000)]
    public string? FailureReason { get; set; }

    [MaxLength(100)]
    public string? Resolution { get; set; }

    [MaxLength(1000)]
    public string? ResolutionNotes { get; set; }

    public DateTime? ResolvedAtUtc { get; set; }

    public DateTime? GatewayCreatedAtUtc { get; set; }

    public DateTime? GatewayUpdatedAtUtc { get; set; }

    public DateTime? GatewayClosedAtUtc { get; set; }

    // =========================================================
    // CONCURRENT UPDATE PROTECTION
    // SQL Server rowversion.
    // =========================================================

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    // =========================================================
    // COMPUTED PROPERTIES
    // =========================================================

    [NotMapped]
    public bool IsWon => Status == StatusWon;

    [NotMapped]
    public bool IsLost => Status == StatusLost;

    [NotMapped]
    public bool IsClosed =>
        Status is StatusWon or StatusLost or StatusClosed;

    [NotMapped]
    public bool IsOpen => !IsClosed;

    [NotMapped]
    public bool IsEvidenceDeadlineExpired =>
        EvidenceDueBy.HasValue &&
        EvidenceDueBy.Value <= DateTime.UtcNow;

    [NotMapped]
    public bool IsActionPending =>
        LastActionStatus is
            ActionStatusRequested or
            ActionStatusProcessing or
            ActionStatusSubmitted or
            ActionStatusUnknown or
            ActionStatusReviewRequired;

    [NotMapped]
    public bool HasVerifiedMerchantIdentity =>
        Provider == "Cashfree" &&
        CashfreeCredentialId is > 0 &&
        HospitalId > 0 &&
        Mode is ("Test" or "Live") &&
        !string.IsNullOrWhiteSpace(GatewayDisputeId) &&
        !string.IsNullOrWhiteSpace(GatewayPaymentId) &&
        Currency == "INR" &&
        Amount > 0m &&
        decimal.Round(Amount, 2) == Amount;

    [NotMapped]
    public bool HasVerifiedDisputeEvidence =>
        GatewayDisputeVerified &&
        GatewayDisputeVerifiedAtUtc.HasValue &&
        HasVerifiedMerchantIdentity;

    [NotMapped]
    public bool HasConfirmedAcceptance =>
        GatewayAcceptanceVerified &&
        GatewayAcceptanceVerifiedAtUtc.HasValue &&
        AcceptedAtUtc.HasValue;

    [NotMapped]
    public bool HasConfirmedContest =>
        GatewayContestVerified &&
        GatewayContestVerifiedAtUtc.HasValue &&
        ContestedAtUtc.HasValue;

    [NotMapped]
    public bool HasConfirmedEvidenceSubmission =>
        EvidenceSubmissionVerified &&
        EvidenceSubmissionVerifiedAtUtc.HasValue &&
        EvidenceSubmittedAtUtc.HasValue;

    // These are local eligibility checks only.
    // The service must independently verify the current gateway
    // status, permissions and durable action reservation.

    private bool IsLocallyActionable =>
        HasVerifiedMerchantIdentity &&
        !IsClosed &&
        !RequiresManualReview &&
        !IsActionPending &&
        !IsEvidenceDeadlineExpired &&
        !HasConfirmedAcceptance &&
        Status is
        (
            StatusCreated or
            StatusOpen or
            StatusEvidenceRequired
        );

    [NotMapped]
    public bool CanAccept =>
        IsLocallyActionable;

    [NotMapped]
    public bool CanContest =>
        IsLocallyActionable &&
        EvidenceDueBy.HasValue;

    [NotMapped]
    public bool CanSubmitEvidence =>
        IsLocallyActionable &&
        EvidenceDueBy.HasValue;

    // This flag is not permission to execute a gateway action.

    [NotMapped]
    public bool RequiresGatewayVerification =>
        !HasVerifiedDisputeEvidence;
}

// =============================================================
// DURABLE HOSPITAL DISPUTE ACTION ENTITY
// =============================================================

// Stores an independent record for every dispute action request.
// The service must reserve the action before contacting Cashfree.
// Unique indexes and restricted deletion must be configured
// in AppDbContext.

public sealed class HospitalPaymentDisputeAction
{
    public long Id { get; set; }

    public long HospitalPaymentDisputeId { get; set; }

    [ForeignKey(nameof(HospitalPaymentDisputeId))]
    public HospitalPaymentDispute Dispute { get; set; } = null!;

    // Original merchant ownership.

    public int HospitalId { get; set; }

    public int? BranchId { get; set; }

    public int CashfreeCredentialId { get; set; }

    [Required, MaxLength(30)]
    public string Provider { get; set; } = "Cashfree";

    [Required, MaxLength(20)]
    public string Mode { get; set; } = "";

    [Required, MaxLength(150)]
    public string GatewayDisputeId { get; set; } = "";

    // Requested action.

    [Required, MaxLength(40)]
    public string ActionType { get; set; } = "";

    [Required, MaxLength(40)]
    public string Status { get; set; } =
        HospitalPaymentDispute.ActionStatusRequested;

    public int RequestedByUserId { get; set; }

    public DateTime RequestedAtUtc { get; set; } =
        DateTime.UtcNow;

    // Stable idempotency identifiers.

    [Required, MaxLength(100)]
    public string IdempotencyKey { get; set; } = "";

    public Guid GatewayIdempotencyKey { get; set; }

    // Hash of canonical request details.
    // Do not store patient documents or secrets in this field.

    [Required, MaxLength(64)]
    public string RequestFingerprint { get; set; } = "";

    // Gateway execution tracking.

    public int AttemptCount { get; set; }

    public DateTime? LastAttemptAtUtc { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }

    public DateTime? CompletedAtUtc { get; set; }

    public DateTime? VerifiedAtUtc { get; set; }

    public bool GatewayActionPerformed { get; set; }

    public bool GatewayActionVerified { get; set; }

    [MaxLength(150)]
    public string? GatewayActionReference { get; set; }

    [MaxLength(100)]
    public string? GatewayStatusBefore { get; set; }

    [MaxLength(100)]
    public string? GatewayStatusAfter { get; set; }

    // Evidence metadata only.
    // No raw documents or patient medical records.

    [MaxLength(100)]
    public string? EvidenceType { get; set; }

    [MaxLength(150)]
    public string? GatewayEvidenceReference { get; set; }

    [MaxLength(64)]
    public string? EvidenceContentSha256 { get; set; }

    // Recovery and failure tracking.

    public bool RequiresManualReview { get; set; }

    public DateTime? NextReconciliationAtUtc { get; set; }

    [MaxLength(100)]
    public string? FailureCode { get; set; }

    [MaxLength(1000)]
    public string? FailureReason { get; set; }

    [MaxLength(1000)]
    public string? ReconciliationNotes { get; set; }

    public DateTime CreatedAtUtc { get; set; } =
        DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } =
        DateTime.UtcNow;

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    // Computed status properties.

    [NotMapped]
    public bool IsPending =>
        Status is
            HospitalPaymentDispute.ActionStatusRequested or
            HospitalPaymentDispute.ActionStatusProcessing or
            HospitalPaymentDispute.ActionStatusSubmitted or
            HospitalPaymentDispute.ActionStatusUnknown or
            HospitalPaymentDispute.ActionStatusReviewRequired;

    [NotMapped]
    public bool IsConfirmed =>
        Status == HospitalPaymentDispute.ActionStatusConfirmed &&
        GatewayActionPerformed &&
        GatewayActionVerified &&
        VerifiedAtUtc.HasValue;

    [NotMapped]
    public bool IsBlocked =>
        Status == HospitalPaymentDispute.ActionStatusBlocked;

    [NotMapped]
    public bool IsFailed =>
        Status == HospitalPaymentDispute.ActionStatusFailed;
}