using System;
using System.ComponentModel.DataAnnotations;

namespace AuthDemo.Models;

public sealed class HospitalPaymentRefund
{
    // =====================================================
    // REFUND STATUS CONSTANTS
    // =====================================================

    public const string StatusRequested = "Requested";

    public const string StatusProcessing = "Processing";

    public const string StatusPending = "pending";

    public const string StatusProcessed = "processed";

    public const string StatusFailed = "failed";

    public const string StatusReviewRequired = "ReviewRequired";

    // =====================================================
    // PRIMARY KEY
    // =====================================================

    public long Id { get; set; }

    // =====================================================
    // ORIGINAL PAYMENT TRANSACTION
    // =====================================================

    public long HospitalPaymentTransactionId { get; set; }

    public HospitalPaymentTransaction Transaction { get; set; }
        = null!;

    // =====================================================
    // HOSPITAL AND BILLING SCOPE
    // =====================================================

    public int HospitalId { get; set; }

    public int BillingId { get; set; }

    // =====================================================
    // PAYMENT PROVIDER
    //
    // Nullable for existing historical refund records.
    // New Cashfree refunds must explicitly set "Cashfree".
    // =====================================================

    [MaxLength(30)]
    public string? Provider { get; set; }

    // =====================================================
    // ORIGINAL CASHFREE MERCHANT CREDENTIAL
    //
    // Preserve the credential associated with the original
    // payment, even after merchant credential rotation.
    //
    // Nullable for historical records.
    // =====================================================

    public int? CashfreeCredentialId { get; set; }

    // =====================================================
    // CASHFREE MERCHANT MODE
    //
    // Test or Live.
    // Nullable for historical records.
    // =====================================================

    [MaxLength(10)]
    public string? Mode { get; set; }

    // =====================================================
    // MERCHANT-GENERATED REFUND ID
    //
    // For new Cashfree refunds, this stores the merchant
    // generated refund_id before sending the gateway request.
    //
    // Existing historical gateway IDs remain unchanged.
    // =====================================================

    [Required, MaxLength(150)]
    public string GatewayRefundId { get; set; } = "";

    // =====================================================
    // CASHFREE GENERATED REFUND ID
    //
    // Cashfree's cf_refund_id returned by the gateway.
    // This is separate from the merchant refund_id.
    // =====================================================

    [MaxLength(150)]
    public string? CfRefundId { get; set; }

    // =====================================================
    // ORIGINAL CASHFREE ORDER ID
    // =====================================================

    [MaxLength(150)]
    public string? GatewayOrderId { get; set; }

    // =====================================================
    // ORIGINAL CASHFREE PAYMENT ID
    // =====================================================

    [MaxLength(150)]
    public string? GatewayPaymentId { get; set; }

    // =====================================================
    // REFUND IDEMPOTENCY
    //
    // Client-generated key used to prevent duplicate
    // refund requests.
    // =====================================================

    [MaxLength(100)]
    public string? IdempotencyKey { get; set; }

    // =====================================================
    // GATEWAY IDEMPOTENCY KEY
    //
    // Persist before contacting Cashfree.
    // Reuse the same value during authorized retries.
    // =====================================================

    public Guid? GatewayIdempotencyKey { get; set; }

    // =====================================================
    // REFUND AMOUNT
    //
    // Supports full and partial refunds.
    // Amount is stored in rupees, not paise.
    // =====================================================

    public decimal Amount { get; set; }

    // Nullable to avoid assigning unverified currency
    // information to historical records.

    [MaxLength(10)]
    public string? Currency { get; set; }

    // =====================================================
    // REFUND STATUS
    // =====================================================

    [Required, MaxLength(30)]
    public string Status { get; set; } = StatusRequested;

    // =====================================================
    // ORIGINAL GATEWAY REFUND STATUS
    //
    // Stores the actual Cashfree status without replacing
    // the application's normalized internal status.
    // =====================================================

    [MaxLength(50)]
    public string? GatewayStatus { get; set; }

    // =====================================================
    // REFUND REASON
    // =====================================================

    [MaxLength(300)]
    public string? Reason { get; set; }

    // =====================================================
    // REFUND REQUESTED BY
    // =====================================================

    public int? RequestedByUserId { get; set; }

    // =====================================================
    // REFUND TIMESTAMPS
    // =====================================================

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? CompletedAt { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public DateTime? GatewayRequestedAtUtc { get; set; }

    public DateTime? LastGatewayCheckAtUtc { get; set; }

    // =====================================================
    // REFUND RECOVERY AND RECONCILIATION
    // =====================================================

    public int RefundReconciliationAttemptCount { get; set; }

    public DateTime? LastRefundReconciliationAttemptAtUtc
    {
        get;
        set;
    }

    public bool RefundRequiresManualReview { get; set; }

    [MaxLength(1000)]
    public string? RefundReconciliationNotes { get; set; }

    // =====================================================
    // REFUND FAILURE DETAILS
    //
    // Store sanitized failure information only.
    // Never store credentials or sensitive gateway payloads.
    // =====================================================

    [MaxLength(100)]
    public string? FailureCode { get; set; }

    [MaxLength(1000)]
    public string? FailureReason { get; set; }

    // =====================================================
    // REFUND SETTLEMENT RECONCILIATION
    //
    // Gateway settlement associated with this refund
    // when confirmed by the original payment provider.
    // =====================================================

    [MaxLength(150)]
    public string? GatewaySettlementId { get; set; }

    // Provider-reported settlement adjustment.
    // Nullable until verified settlement data is available.

    public decimal? SettlementAdjustmentAmount { get; set; }

    // Provider-reported settlement fees.

    public decimal? SettlementFeeAmount { get; set; }

    // Provider-reported settlement taxes.

    public decimal? SettlementTaxAmount { get; set; }

    // Pending, Matched, Mismatch, ManualReview.

    [Required, MaxLength(30)]
    public string SettlementReconciliationStatus { get; set; }
        = "Pending";

    // Date and time settlement reconciliation completed.

    public DateTime? SettlementReconciledAtUtc { get; set; }

    // Settlement date reported by the payment provider.

    public DateTime? GatewaySettledAtUtc { get; set; }

    // Reason for settlement mismatch or manual review.

    [MaxLength(1000)]
    public string? SettlementReconciliationNotes { get; set; }
}