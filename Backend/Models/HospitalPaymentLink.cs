using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Models;

public class HospitalPaymentLink
{
    public static IQueryable<HospitalPaymentLink> ActiveCashfreeReservations(
        IQueryable<HospitalPaymentLink> source,
        int hospitalId,
        int billingId) =>
        source.AsNoTracking().Where(x =>
            x.HospitalId == hospitalId &&
            x.BillingId == billingId &&
            x.Provider == "Cashfree" &&
            x.Status != StatusPaid &&
            !(x.Status == StatusCancelled && x.GatewayCancelledAtUtc != null) &&
            !(x.Status == StatusExpired &&
              x.GatewayStatus == "EXPIRED" &&
              x.ReconciledAtUtc != null &&
              x.GatewayPaymentId == null &&
              x.HospitalPaymentOrderId == null &&
              x.HospitalPaymentTransactionId == null));
    // =====================================================
    // PAYMENT LINK STATUS CONSTANTS
    // =====================================================

    public const string StatusCreating = "Creating";

    public const string StatusActive = "Active";

    public const string StatusPaid = "Paid";

    public const string StatusExpired = "Expired";

    public const string StatusCancelled = "Cancelled";

    public const string StatusFailed = "Failed";

    public const string StatusReviewRequired = "ReviewRequired";

    // =====================================================
    // PRIMARY KEY
    // =====================================================

    public long Id { get; set; }

    // =====================================================
    // HOSPITAL AND INVOICE OWNERSHIP
    // =====================================================

    public int HospitalId { get; set; }

    public int BillingId { get; set; }

    // Nullable for existing historical payment links.

    public int? BranchId { get; set; }

    public int? PatientId { get; set; }

    // =====================================================
    // PAYMENT PROVIDER
    //
    // New payment links must explicitly use Cashfree.
    // Nullable for existing historical links.
    // =====================================================

    [MaxLength(30)]
    public string? Provider { get; set; }

    // =====================================================
    // ORIGINAL CASHFREE MERCHANT CREDENTIAL
    //
    // Persist the original credential before contacting
    // Cashfree. Do not switch credentials during recovery.
    // =====================================================

    public int? CashfreeCredentialId { get; set; }

    // Test or Live.

    [MaxLength(10)]
    public string? Mode { get; set; }

    // =====================================================
    // PUBLIC PAYMENT LINK TOKEN
    //
    // Store only the SHA-256 hash of the application's
    // public access token.
    //
    // Never store the original public token here.
    // =====================================================

    [Required]
    [MaxLength(64)]
    public string TokenHash { get; set; } = string.Empty;

    // =====================================================
    // CASHFREE PAYMENT LINK IDENTIFIERS
    //
    // GatewayLinkId:
    // Merchant-generated Cashfree link_id.
    //
    // CfLinkId:
    // Cashfree-generated cf_link_id.
    // =====================================================

    [MaxLength(150)]
    public string? GatewayLinkId { get; set; }

    [MaxLength(150)]
    public string? CfLinkId { get; set; }

    // =====================================================
    // CASHFREE PAYMENT LINK URL
    //
    // Store the provider-returned hosted payment URL.
    // Treat this as sensitive payment-session information.
    //
    // Return it only through authorized endpoints or
    // validated public-token access.
    // =====================================================

    [MaxLength(2048)]
    public string? GatewayPaymentLinkUrl { get; set; }

    // =====================================================
    // PAYMENT AMOUNT
    //
    // Full invoice payment or a selected partial amount.
    //
    // All amounts are in INR rupees, not paise.
    //
    // Nullable for historical payment links.
    // =====================================================

    public decimal? Amount { get; set; }

    [MaxLength(10)]
    public string? Currency { get; set; }

    // Independently verified and allocated payment amount.

    public decimal? PaidAmount { get; set; }

    // =====================================================
    // PAYMENT LINK PURPOSE
    // =====================================================

    [MaxLength(300)]
    public string? Purpose { get; set; }

    // =====================================================
    // PAYMENT LINK IDEMPOTENCY
    //
    // Prevent duplicate payment links when a receptionist
    // retries a request or clicks Generate multiple times.
    // =====================================================

    [MaxLength(100)]
    public string? IdempotencyKey { get; set; }

    // Persist before sending a Cashfree mutation request.

    public Guid? GatewayIdempotencyKey { get; set; }

    // =====================================================
    // PAYMENT LINK STATUS
    //
    // Nullable for historical token-based links.
    //
    // New Cashfree links must start with StatusCreating.
    // =====================================================

    [MaxLength(30)]
    public string? Status { get; set; }

    // Original status returned by Cashfree.

    [MaxLength(50)]
    public string? GatewayStatus { get; set; }

    // =====================================================
    // VERIFIED PAYMENT ORDER MAPPING
    //
    // Cashfree payment links can produce gateway orders.
    //
    // These properties identify the verified order and
    // successful payment used for financial allocation.
    //
    // This design allows one successful allocation per
    // fixed-amount payment link.
    // =====================================================

    public long? HospitalPaymentOrderId { get; set; }

    [MaxLength(150)]
    public string? GatewayOrderId { get; set; }

    [MaxLength(150)]
    public string? GatewayPaymentId { get; set; }

    public long? HospitalPaymentTransactionId { get; set; }

    // =====================================================
    // PAYMENT LINK TIMESTAMPS
    // =====================================================

    public DateTime CreatedAtUtc { get; set; }
        = DateTime.UtcNow;

    // Requested local payment link expiration.

    public DateTime ExpiresAtUtc { get; set; }

    // Actual expiration confirmed by Cashfree.

    public DateTime? GatewayExpiresAtUtc { get; set; }

    // Gateway creation request timestamp.

    public DateTime? GatewayRequestedAtUtc { get; set; }

    // When Cashfree link creation was confirmed.

    public DateTime? GatewayCreatedAtUtc { get; set; }

    // Last local update.

    public DateTime? UpdatedAtUtc { get; set; }

    // Last independent gateway status verification.

    public DateTime? LastGatewayCheckAtUtc { get; set; }

    // When payment was verified and allocated.

    public DateTime? PaidAtUtc { get; set; }

    // =====================================================
    // PAYMENT LINK REVOCATION AND CANCELLATION
    //
    // RevokedAtUtc disables application-level access.
    //
    // Revocation alone does not prove that the Cashfree
    // hosted link has been cancelled.
    // =====================================================

    public DateTime? RevokedAtUtc { get; set; }

    public DateTime? GatewayCancelledAtUtc { get; set; }

    public int? RevokedByUserId { get; set; }

    [MaxLength(300)]
    public string? RevocationReason { get; set; }

    // =====================================================
    // STAFF MEMBER WHO CREATED THE PAYMENT LINK
    // =====================================================

    public int? CreatedByUserId { get; set; }

    // =====================================================
    // PAYMENT LINK RECOVERY AND RECONCILIATION
    //
    // Handle missing webhooks, uncertain gateway responses,
    // network failures and interrupted payment allocation.
    // =====================================================

    public int ReconciliationAttemptCount { get; set; }

    public DateTime? LastReconciliationAttemptAtUtc
    {
        get;
        set;
    }

    public DateTime? ReconciledAtUtc { get; set; }

    public bool RequiresManualReview { get; set; }

    [MaxLength(1000)]
    public string? ReconciliationNotes { get; set; }

    // =====================================================
    // FAILURE DETAILS
    //
    // Store sanitized error information only.
    // Never store merchant credentials or sensitive
    // gateway request payloads.
    // =====================================================

    [MaxLength(100)]
    public string? FailureCode { get; set; }

    [MaxLength(1000)]
    public string? FailureReason { get; set; }

    // =====================================================
    // NAVIGATION PROPERTY
    //
    // Preserve the existing Billing relationship.
    // =====================================================

    public Billing Billing { get; set; } = null!;

    // =====================================================
    // COMPUTED PROPERTY - LOCAL LINK EXPIRATION
    // =====================================================

    [NotMapped]
    public bool IsExpired =>
        ExpiresAtUtc <= DateTime.UtcNow ||
        (GatewayExpiresAtUtc.HasValue &&
         GatewayExpiresAtUtc.Value <= DateTime.UtcNow);

    // =====================================================
    // COMPUTED PROPERTY - PAYMENT COMPLETED
    //
    // Status must only be set to Paid after independent
    // gateway verification and financial allocation.
    // =====================================================

    [NotMapped]
    public bool IsPaid =>
        Status == StatusPaid &&
        PaidAtUtc.HasValue &&
        Amount.HasValue &&
        Amount.Value > 0m &&
        PaidAmount.HasValue &&
        PaidAmount.Value == Amount.Value &&
        HospitalPaymentTransactionId.HasValue &&
        HospitalPaymentTransactionId.Value > 0 &&
        !string.IsNullOrWhiteSpace(GatewayPaymentId);

    // =====================================================
    // COMPUTED PROPERTY - APPLICATION LINK ACTIVE
    //
    // Preserve historical token-based link behaviour.
    //
    // New Cashfree links must also have valid merchant,
    // amount and gateway identity information.
    //
    // This is a local eligibility check, not live
    // confirmation of the gateway's payment status.
    // =====================================================

    [NotMapped]
    public bool IsActive
    {
        get
        {
            if (RevokedAtUtc.HasValue ||
                GatewayCancelledAtUtc.HasValue ||
                IsExpired ||
                RequiresManualReview ||
                IsPaid)
            {
                return false;
            }

            // Preserve existing historical link behaviour.
            // New payment creation endpoints must separately
            // enforce Cashfree-only payment processing.

            if (string.IsNullOrWhiteSpace(Provider))
            {
                return string.IsNullOrWhiteSpace(Status) ||
                       Status == StatusActive;
            }

            return Provider == "Cashfree" &&
                   Status == StatusActive &&
                   CashfreeCredentialId.HasValue &&
                   CashfreeCredentialId.Value > 0 &&
                   Mode is ("Test" or "Live") &&
                   Amount.HasValue &&
                   Amount.Value > 0m &&
                   Currency == "INR" &&
                   !string.IsNullOrWhiteSpace(GatewayLinkId) &&
                   !string.IsNullOrWhiteSpace(
                       GatewayPaymentLinkUrl);
        }
    }
}