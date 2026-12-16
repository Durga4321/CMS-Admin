using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

public sealed class HospitalGatewaySettlement
{
    // ==========================================
    // STATUS CONSTANTS
    // ==========================================

    public const string StatusCreated = "created";
    public const string StatusPending = "pending";
    public const string StatusProcessing = "processing";
    public const string StatusProcessed = "processed";
    public const string StatusFailed = "failed";
    public const string StatusReversed = "reversed";

    public const string ReconciliationPending = "Pending";
    public const string ReconciliationMatched = "Matched";
    public const string ReconciliationReview = "Review";
    public const string ReconciliationFailed = "Failed";

    // ==========================================
    // EXISTING SETTLEMENT INFORMATION
    // ==========================================

    public long Id { get; set; }

    public int HospitalId { get; set; }

    [Required, MaxLength(20)]
    public string Mode { get; set; } = "Test";

    [Required, MaxLength(150)]
    public string SettlementId { get; set; } = "";

    [Required, MaxLength(30)]
    public string Status { get; set; } = StatusCreated;

    // Net settlement payout in INR.
    public decimal Amount { get; set; }

    public decimal FeeAmount { get; set; }

    public decimal TaxAmount { get; set; }

    [MaxLength(150)]
    public string? Utr { get; set; }

    public DateTime SettledAt { get; set; }

    public DateTime SyncedAt { get; set; } = DateTime.UtcNow;

    // ==========================================
    // CASHFREE PROVIDER INFORMATION
    // ==========================================

    // Nullable to preserve historical settlement records.
    [MaxLength(30)]
    public string? Provider { get; set; }

    // Original merchant credential used to fetch
    // and verify this settlement.
    public int? CashfreeCredentialId { get; set; }

    [MaxLength(150)]
    public string? CfSettlementId { get; set; }

    [MaxLength(150)]
    public string? ProviderMerchantAccountId { get; set; }

    [MaxLength(150)]
    public string? GatewaySettlementReference { get; set; }

    [MaxLength(10)]
    public string? Currency { get; set; }

    [MaxLength(100)]
    public string? GatewayStatus { get; set; }

    [MaxLength(30)]
    public string? GatewayApiVersion { get; set; }

    // ==========================================
    // SETTLEMENT FINANCIAL INFORMATION
    // ==========================================

    public decimal? GrossAmount { get; set; }

    public decimal? NetAmount { get; set; }

    public decimal? TotalCreditAmount { get; set; }

    public decimal? TotalDebitAmount { get; set; }

    public decimal? TotalRefundAmount { get; set; }

    public decimal? TotalChargebackAmount { get; set; }

    public decimal? TotalReversalAmount { get; set; }

    public decimal? TotalAdjustmentAmount { get; set; }

    // ==========================================
    // GATEWAY SETTLEMENT TIMESTAMPS
    // ==========================================

    public DateTime? GatewayCreatedAtUtc { get; set; }

    public DateTime? GatewayUpdatedAtUtc { get; set; }

    public DateTime? GatewayProcessedAtUtc { get; set; }

    public DateTime? GatewayFailedAtUtc { get; set; }

    public DateTime? GatewayReversedAtUtc { get; set; }

    public DateTime? ExpectedSettlementAtUtc { get; set; }

    public DateTime? LastGatewayCheckAtUtc { get; set; }

    // ==========================================
    // PAYOUT VERIFICATION
    // ==========================================

    public bool GatewayVerified { get; set; }

    public DateTime? GatewayVerifiedAtUtc { get; set; }

    public bool PayoutVerified { get; set; }

    public DateTime? PayoutVerifiedAtUtc { get; set; }

    public bool MerchantIdentityVerified { get; set; }

    public DateTime? MerchantIdentityVerifiedAtUtc { get; set; }

    // ==========================================
    // SETTLEMENT RECONCILIATION
    // ==========================================

    [Required, MaxLength(30)]
    public string ReconciliationStatus { get; set; }
        = ReconciliationPending;

    public DateTime? ReconciledAtUtc { get; set; }

    public decimal MatchedPaymentAmount { get; set; }

    public decimal MatchedRefundAmount { get; set; }

    public decimal ExpectedNetAmount { get; set; }

    public decimal SettlementDifference { get; set; }

    public int MatchedPaymentCount { get; set; }

    public int MatchedRefundCount { get; set; }

    public int UnmatchedTransactionCount { get; set; }

    [MaxLength(1000)]
    public string? ReconciliationNotes { get; set; }

    // ==========================================
    // CHARGEBACK AND ADJUSTMENT RECONCILIATION
    // ==========================================

    public decimal MatchedChargebackAmount { get; set; }

    public decimal MatchedReversalAmount { get; set; }

    public decimal MatchedAdjustmentAmount { get; set; }

    public int MatchedChargebackCount { get; set; }

    public int MatchedReversalCount { get; set; }

    public int MatchedAdjustmentCount { get; set; }

    public int UnsupportedTransactionCount { get; set; }

    // ==========================================
    // RECONCILIATION SAFEGUARDS
    // ==========================================

    public DateTime? LastReconciliationAttemptAtUtc { get; set; }

    public int ReconciliationAttemptCount { get; set; }

    public bool RequiresManualReview { get; set; }

    public int GatewayTransactionCount { get; set; }

    public int UnmatchedGatewayTransactionCount { get; set; }

    public int UnmatchedLocalTransactionCount { get; set; }

    public DateTime? GatewayEvidenceFetchedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    // ==========================================
    // SETTLEMENT EVIDENCE
    // ==========================================

    public bool GatewayEvidenceComplete { get; set; }

    public int GatewayEvidencePageCount { get; set; }

    [MaxLength(64)]
    public string? GatewayEvidenceHash { get; set; }

    [MaxLength(150)]
    public string? GatewayReportId { get; set; }

    [MaxLength(1000)]
    public string? GatewayEvidenceNotes { get; set; }

    // ==========================================
    // SYNCHRONIZATION TRACKING
    // ==========================================

    public int SyncAttemptCount { get; set; }

    public DateTime? LastSyncAttemptAtUtc { get; set; }

    public DateTime? LastSuccessfulSyncAtUtc { get; set; }

    public DateTime? NextSyncAttemptAtUtc { get; set; }

    public DateTime? NextReconciliationAttemptAtUtc { get; set; }

    public bool RetryDisabled { get; set; }

    [MaxLength(64)]
    public string? DeduplicationKey { get; set; }

    // ==========================================
    // ERROR TRACKING
    // ==========================================

    [MaxLength(100)]
    public string? LastErrorCode { get; set; }

    [MaxLength(1000)]
    public string? LastErrorMessage { get; set; }

    public DateTime? LastErrorAtUtc { get; set; }

    // ==========================================
    // MANUAL REVIEW
    // ==========================================

    public int? ReviewedByUserId { get; set; }

    public DateTime? ReviewedAtUtc { get; set; }

    [MaxLength(1000)]
    public string? ReviewNotes { get; set; }

    // ==========================================
    // COMPUTED PROPERTIES
    // These properties are not stored in SQL.
    // ==========================================

    [NotMapped]
    public bool IsCashfreeSettlement =>
        string.Equals(
            Provider,
            "Cashfree",
            StringComparison.Ordinal);

    [NotMapped]
    public bool HasPinnedCredential =>
        CashfreeCredentialId.HasValue &&
        CashfreeCredentialId.Value > 0;

    [NotMapped]
    public bool IsProcessed =>
        string.Equals(
            Status,
            StatusProcessed,
            StringComparison.OrdinalIgnoreCase);

    [NotMapped]
    public bool IsFailed =>
        string.Equals(
            Status,
            StatusFailed,
            StringComparison.OrdinalIgnoreCase);

    [NotMapped]
    public bool IsReversed =>
        string.Equals(
            Status,
            StatusReversed,
            StringComparison.OrdinalIgnoreCase);

    [NotMapped]
    public bool IsReconciled =>
        IsProcessed &&
        string.Equals(
            ReconciliationStatus,
            ReconciliationMatched,
            StringComparison.OrdinalIgnoreCase) &&
        ReconciledAtUtc.HasValue &&
        SettlementDifference == 0m &&
        UnmatchedTransactionCount == 0 &&
        UnmatchedGatewayTransactionCount == 0 &&
        UnmatchedLocalTransactionCount == 0 &&
        UnsupportedTransactionCount == 0 &&
        !RequiresManualReview;

    [NotMapped]
    public bool HasVerifiedPayout =>
        IsCashfreeSettlement &&
        HasPinnedCredential &&
        HospitalId > 0 &&
        Mode is ("Test" or "Live") &&
        Currency == "INR" &&
        GatewayVerified &&
        GatewayVerifiedAtUtc.HasValue &&
        MerchantIdentityVerified &&
        MerchantIdentityVerifiedAtUtc.HasValue &&
        PayoutVerified &&
        PayoutVerifiedAtUtc.HasValue &&
        IsProcessed &&
        Amount > 0m &&
        !string.IsNullOrWhiteSpace(SettlementId) &&
        !string.IsNullOrWhiteSpace(Utr);

    [NotMapped]
    public bool HasCompleteEvidence =>
        GatewayEvidenceComplete &&
        GatewayEvidenceFetchedAtUtc.HasValue &&
        GatewayTransactionCount > 0 &&
        GatewayEvidencePageCount > 0 &&
        !string.IsNullOrWhiteSpace(GatewayEvidenceHash);

    [NotMapped]
    public bool IsFullyVerified =>
        IsReconciled &&
        HasVerifiedPayout &&
        HasCompleteEvidence;

    [NotMapped]
    public bool CanReconcile =>
        HasVerifiedPayout &&
        !RequiresManualReview &&
        !RetryDisabled &&
        string.Equals(
            ReconciliationStatus,
            ReconciliationPending,
            StringComparison.OrdinalIgnoreCase) &&
        (!NextReconciliationAttemptAtUtc.HasValue ||
         NextReconciliationAttemptAtUtc.Value <= DateTime.UtcNow);

    [NotMapped]
    public bool NeedsAttention =>
        RequiresManualReview ||
        IsFailed ||
        IsReversed ||
        SettlementDifference != 0m ||
        UnmatchedTransactionCount > 0 ||
        UnmatchedGatewayTransactionCount > 0 ||
        UnmatchedLocalTransactionCount > 0 ||
        UnsupportedTransactionCount > 0 ||
        (IsProcessed && !IsFullyVerified);


    // Independent chargeback event records. A settlement summary is not
    // proof that an individual dispute debit or reversal occurred.
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Collections.Generic.ICollection<HospitalChargebackAdjustment>
        ChargebackAdjustments
    { get; set; } =
        new System.Collections.Generic.List<HospitalChargebackAdjustment>();
}

// Each record represents one provider event, not an aggregate payout.
// AppDbContext must configure unique event identity and restricted deletion.
// Only a verified posting service may transition this record to Posted.
public sealed class HospitalChargebackAdjustment
{
    public const string TypeDebit = "Debit";
    public const string TypeReversal = "Reversal";
    public const string TypeFee = "Fee";
    public const string TypeTax = "Tax";
    public const string TypeFeeReversal = "FeeReversal";
    public const string TypeTaxReversal = "TaxReversal";

    public const string StatusCandidate = "Candidate";
    public const string StatusReviewRequired = "ReviewRequired";
    public const string StatusVerified = "Verified";
    public const string StatusPosted = "Posted";

    public long Id { get; set; }
    public long HospitalGatewaySettlementId { get; set; }

    [ForeignKey(nameof(HospitalGatewaySettlementId))]
    [System.Text.Json.Serialization.JsonIgnore]
    public HospitalGatewaySettlement Settlement { get; set; } = null!;

    public int HospitalId { get; set; }
    public int? BranchId { get; set; }
    public int? BillingId { get; set; }
    public int CashfreeCredentialId { get; set; }

    // A candidate must not be attributed to a dispute by amount alone.
    public long? HospitalPaymentDisputeId { get; set; }
    public long? HospitalPaymentTransactionId { get; set; }

    [Required, MaxLength(30)]
    public string Provider { get; set; } = "Cashfree";

    [Required, MaxLength(20)]
    public string Mode { get; set; } = "";

    [Required, MaxLength(150)]
    public string GatewaySettlementId { get; set; } = "";

    [Required, MaxLength(150)]
    public string GatewayEventId { get; set; } = "";

    [Required, MaxLength(100)]
    public string GatewayEventType { get; set; } = "";

    [MaxLength(150)]
    public string? GatewayDisputeId { get; set; }

    [MaxLength(150)]
    public string? GatewayPaymentId { get; set; }

    [MaxLength(150)]
    public string? GatewayOrderId { get; set; }

    // Reversals must be linked to their original verified adjustment
    // before posting. Never infer a reversal from a dispute status.
    public long? OriginalAdjustmentId { get; set; }

    [MaxLength(40)]
    public string? AdjustmentType { get; set; }

    [Required, MaxLength(10)]
    public string Currency { get; set; } = "INR";

    // Raw normalized amounts from the provider event.
    // Do not sum gross, net, fees and tax as independent debits.
    [Column(TypeName = "decimal(18,2)")]
    public decimal GrossAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal DebitAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal CreditAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal FeeAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TaxAmount { get; set; }

    // Signed accounting effect, populated only by a verified posting service.
    [Column(TypeName = "decimal(18,2)")]
    public decimal? PostedAmount { get; set; }

    [Required, MaxLength(40)]
    public string Status { get; set; } = StatusCandidate;

    [Required, MaxLength(64)]
    public string EvidenceHash { get; set; } = "";

    [MaxLength(30)]
    public string? GatewayApiVersion { get; set; }

    public DateTime? GatewayEventAtUtc { get; set; }
    public DateTime EvidenceFetchedAtUtc { get; set; }
    public bool GatewayEvidenceVerified { get; set; }
    public bool OriginalPaymentVerified { get; set; }
    public DateTime? VerifiedAtUtc { get; set; }
    public bool FinancialImpactApplied { get; set; }
    public DateTime? PostedAtUtc { get; set; }

    // Stable posting identifier; unique when present. The posting service
    // must atomically persist this key and any accounting entries.
    public Guid? PostingIdempotencyKey { get; set; }

    public bool RequiresManualReview { get; set; } = true;

    [MaxLength(100)]
    public string? FailureCode { get; set; }

    [MaxLength(1000)]
    public string? ReviewNotes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    [NotMapped]
    public bool IsPosted =>
        Status == StatusPosted &&
        GatewayEvidenceVerified &&
        OriginalPaymentVerified &&
        VerifiedAtUtc.HasValue &&
        FinancialImpactApplied &&
        PostedAtUtc.HasValue &&
        PostedAmount.HasValue &&
        PostingIdempotencyKey.HasValue &&
        PostingIdempotencyKey.Value != Guid.Empty;

    [NotMapped]
    public bool HasDisputeMapping =>
        HospitalPaymentDisputeId is > 0 &&
        HospitalPaymentTransactionId is > 0 &&
        BillingId is > 0 &&
        !string.IsNullOrWhiteSpace(GatewayDisputeId) &&
        !string.IsNullOrWhiteSpace(GatewayPaymentId) &&
        !string.IsNullOrWhiteSpace(GatewayOrderId);

    // No model property authorizes financial posting. Identity, evidence,
    // overlap, reversal limits and unique keys require transactional checks.
}
