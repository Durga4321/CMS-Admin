using Microsoft.AspNetCore.Mvc;

namespace AuthDemo.Controllers;

// Legacy DTO retained for source compatibility only.
public class VerifyCmsSubscriptionPaymentDto
{
    public int PurchaseId { get; set; }
    public string RazorpayOrderId { get; set; } = "";
    public string RazorpayPaymentId { get; set; } = "";
    public string RazorpaySignature { get; set; } = "";
}

// Retired controller. Cashfree controller owns the subscription payment routes.
// No route attributes, gateway dependencies, or financial operations remain.
// NonController explicitly excludes this type from MVC controller discovery.
[NonController]
public sealed class CmsSubscriptionRazorpayController
{
    public sealed class CmsRefundRequestDto
    {
        public decimal Amount { get; set; }
        public string? Reason { get; set; }
        public string? IdempotencyKey { get; set; }
    }
}
