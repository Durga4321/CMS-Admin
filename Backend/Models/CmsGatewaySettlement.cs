using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

public sealed class CmsGatewaySettlement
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

    // Nullable to preserve historical Razorpay records.
    [MaxLength(30)]
    public string? Provider { get; set; }

    // Original CMS owner merchant credential.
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
    // FINANCIAL INFORMATION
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
    // SUBSCRIPTION SETTLEMENT RECONCILIATION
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
    // SYNCHRONIZATION AND RETRY TRACKING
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
    // TRANSACTION MATCHING AND BANK EVIDENCE
    // ==========================================

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    // Bank confirmation is separate from gateway payout evidence.
    public bool BankCreditVerified { get; set; }

    public DateTime? BankCreditVerifiedAtUtc { get; set; }

    public decimal? BankCreditAmount { get; set; }

    [MaxLength(150)]
    public string? BankCreditReference { get; set; }

    // Only independently matched transaction evidence can set this flag.
    public bool TransactionMatchingVerified { get; set; }

    public DateTime? TransactionMatchingVerifiedAtUtc { get; set; }

    [MaxLength(64)]
    public string? MatchedTransactionEvidenceHash { get; set; }

    [NotMapped]
    public bool HasVerifiedBankCredit =>
        HasVerifiedPayout && Mode == "Live" &&
        BankCreditVerified && BankCreditVerifiedAtUtc.HasValue &&
        BankCreditAmount == Amount &&
        !string.IsNullOrWhiteSpace(BankCreditReference);

    [NotMapped]
    public bool HasVerifiedTransactionMatching =>
        HasVerifiedPayout && HasCompleteEvidence &&
        TransactionMatchingVerified && TransactionMatchingVerifiedAtUtc.HasValue &&
        !string.IsNullOrWhiteSpace(MatchedTransactionEvidenceHash) &&
        string.Equals(MatchedTransactionEvidenceHash, GatewayEvidenceHash,
            StringComparison.Ordinal) &&
        ExpectedNetAmount == Amount &&
        IsReconciled;

    [NotMapped]
    public bool IsBankReconciled =>
        HasVerifiedTransactionMatching && HasVerifiedBankCredit;

    // ==========================================
    // COMPUTED PROPERTIES
    // Not persisted in SQL Server.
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
    public bool HasVerifiedPayout =>
        IsCashfreeSettlement &&
        HasPinnedCredential &&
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
        GatewayEvidencePageCount > 0 &&
        GatewayTransactionCount > 0 &&
        !string.IsNullOrWhiteSpace(GatewayEvidenceHash);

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
    public bool IsFullyVerified =>
        HasVerifiedPayout &&
        HasVerifiedTransactionMatching;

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
}