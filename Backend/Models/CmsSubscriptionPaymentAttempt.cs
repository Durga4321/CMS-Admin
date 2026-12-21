using System;
using System.ComponentModel.DataAnnotations;

namespace AuthDemo.Models;

/// <summary>
/// Durable history of each Cashfree order attempt created for a CMS subscription purchase.
/// Preserves prior order identities and pinned credentials across explicit session restarts
/// so late webhooks and manual verifications reconcile safely without creating duplicate subscriptions.
/// </summary>
public class CmsSubscriptionPaymentAttempt
{
    public long Id { get; set; }

    public int SubscriptionPurchaseId { get; set; }
    public SubscriptionPurchase? SubscriptionPurchase { get; set; }

    public int? HospitalId { get; set; }
    public int? AdminUserId { get; set; }

    public int AttemptNumber { get; set; }

    [Required]
    [MaxLength(20)]
    public string GatewayMode { get; set; } = string.Empty;

    public int CashfreeCredentialId { get; set; }

    [Required]
    [MaxLength(150)]
    public string GatewayOrderId { get; set; } = string.Empty;

    public Guid PaymentIdempotencyKey { get; set; }

    [MaxLength(150)]
    public string? CfOrderId { get; set; }

    [MaxLength(2048)]
    public string? PaymentSessionId { get; set; }

    public decimal Amount { get; set; }

    [Required]
    [MaxLength(10)]
    public string Currency { get; set; } = "INR";

    [Required]
    [MaxLength(40)]
    public string Status { get; set; } = "Pending";

    [MaxLength(40)]
    public string? GatewayOrderStatus { get; set; }

    [MaxLength(150)]
    public string? GatewayPaymentId { get; set; }

    public bool IsGatewayPaymentVerified { get; set; }
    public DateTime? GatewayVerifiedAtUtc { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public DateTime? TerminatedAtUtc { get; set; }
    public DateTime? SupersededAtUtc { get; set; }

    [MaxLength(150)]
    public string? ReplacedByGatewayOrderId { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
