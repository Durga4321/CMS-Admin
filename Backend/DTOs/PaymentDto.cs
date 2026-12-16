using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace AuthDemo.Controllers;

// =====================================================
// HOSPITAL CASHFREE PAYMENT ORDER REQUEST
// =====================================================

public sealed class CreateHospitalPaymentOrderDto
{
    [Range(1, int.MaxValue)]
    public int BillingId { get; set; }

    // Null means the available outstanding invoice balance.
    // A positive amount supports partial payment.

    public decimal? Amount { get; set; }

    [MaxLength(100)]
    public string? IdempotencyKey { get; set; }
}

// =====================================================
// HOSPITAL CASHFREE PAYMENT VERIFICATION REQUEST
// =====================================================

public sealed class VerifyHospitalPaymentDto
{
    [Required]
    [MaxLength(150)]
    public string LocalOrderId { get; set; } = "";

    // Cashfree merchant-generated order ID.

    [MaxLength(150)]
    public string? CashfreeOrderId { get; set; }

    // Cashfree-generated successful payment ID.
    // If omitted, the backend can discover the payment
    // using the original Cashfree order.

    [MaxLength(150)]
    public string? CashfreePaymentId { get; set; }

    // =================================================
    // TEMPORARY LEGACY COMPATIBILITY
    //
    // Remove these properties during final Razorpay
    // dependency cleanup after checking all callers.
    //
    // Never use these fields for Cashfree verification.
    // =================================================

    [Obsolete("Legacy Razorpay field. Use CashfreeOrderId.")]
    public string RazorpayOrderId { get; set; } = "";

    [Obsolete("Legacy Razorpay field. Use CashfreePaymentId.")]
    public string RazorpayPaymentId { get; set; } = "";

    [Obsolete("Cashfree payments require server-side verification.")]
    public string RazorpaySignature { get; set; } = "";
}

// =====================================================
// HOSPITAL CASHFREE REFUND REQUEST
//
// Full refund:
//     Amount = null
//
// Partial refund:
//     Amount = requested refund amount
//
// All amounts are in INR rupees, not paise.
// =====================================================

public sealed class CreateHospitalRefundDto
{
    // Null means refund the entire remaining
    // refundable amount of the original payment.
    //
    // The refund service must validate:
    // - Positive amount.
    // - Maximum two decimal places.
    // - Original captured payment amount.
    // - Previously successful refunds.
    // - Pending and uncertain refund reservations.
    // - Applicable dispute restrictions.

    public decimal? Amount { get; set; }

    // Reason for requesting the refund.

    [MaxLength(300)]
    public string? Reason { get; set; }

    // Stable client-generated refund request key.
    // The same key must be reused when retrying
    // the same refund request.

    [Required]
    [MaxLength(100)]
    public string IdempotencyKey { get; set; } = "";
}

// =====================================================
// HOSPITAL SETTLEMENT IMPORT ROW
//
// Imported values must not be treated as verified
// Cashfree settlement evidence without independent
// gateway verification.
// =====================================================

public sealed class SettlementImportRowDto
{
    [Required]
    [MaxLength(150)]
    public string GatewayPaymentId { get; set; } = "";

    [Required]
    [MaxLength(150)]
    public string SettlementId { get; set; } = "";

    // Original gross payment amount in INR.

    public decimal GrossAmount { get; set; }

    // Gateway processing fees in INR.

    public decimal FeeAmount { get; set; }

    // Tax charged on gateway fees in INR.

    public decimal TaxAmount { get; set; }

    // Settlement date reported by the payment provider.

    public DateTime SettledAt { get; set; }
}

// =====================================================
// HOSPITAL SETTLEMENT IMPORT REQUEST
// =====================================================

public sealed class SettlementImportDto
{
    [Required]
    [MinLength(1)]
    public List<SettlementImportRowDto> Rows { get; set; }
        = new();
}

// =====================================================
// HOSPITAL CASHFREE DISPUTE CONTEST REQUEST
//
// Existing fields are preserved.
// Provider-specific dispute evidence types must be
// validated by the dispute service before submission.
// =====================================================

public sealed class ContestPaymentDisputeDto
{
    // Optional disputed amount.
    // Validate against the original dispute amount.

    public decimal? Amount { get; set; }

    // Explanation supplied by the hospital administrator.

    public string Summary { get; set; } = "";

    // Existing application evidence category.
    // Map to a supported Cashfree evidence category
    // before sending the gateway request.

    public string EvidenceType { get; set; }
        = "billing_proof";

    // References to supporting evidence documents.
    // The service must validate document ownership.

    public List<string> DocumentIds { get; set; }
        = new();
}

// =====================================================
// CMS OWNER SUBSCRIPTION SETTLEMENT IMPORT ROW
//
// CMS subscription settlements must remain separate
// from hospital patient payment settlements.
// =====================================================

public sealed class CmsSettlementRowDto
{
    [Range(1, int.MaxValue)]
    public int PurchaseId { get; set; }

    [Required]
    [MaxLength(150)]
    public string GatewayPaymentId { get; set; } = "";

    [Required]
    [MaxLength(150)]
    public string SettlementId { get; set; } = "";

    // Merchant mode must be Test or Live.

    [Required]
    [RegularExpression("^(Test|Live)$")]
    public string Mode { get; set; } = "Test";

    // Original subscription payment amount in INR.

    public decimal GrossAmount { get; set; }

    // Gateway processing fees.

    public decimal FeeAmount { get; set; }

    // Gateway fee tax.

    public decimal TaxAmount { get; set; }

    // Settlement date reported by the gateway.

    public DateTime SettledAt { get; set; }
}