using System.Threading.Tasks;
using AuthDemo.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AuthDemo.Controllers;

// =====================================================
// PAYMENTS - CMS OWNER CASHFREE WEBHOOK CONTROLLER
//
// Thin controller delegating to CashfreeWebhookRequestReader
// and CmsSubscriptionWebhookProcessor.
// =====================================================

[ApiController]
[Route("api/cms/subscription-payments/webhook")]
public sealed class CmsSubscriptionWebhookController : ControllerBase
{
    private readonly CmsSubscriptionWebhookProcessor _processor;

    public CmsSubscriptionWebhookController(CmsSubscriptionWebhookProcessor processor)
    {
        _processor = processor;
    }

    [AllowAnonymous]
    [HttpPost]
    [HttpPost("{webhookMode}")]
    [RequestSizeLimit(CashfreeWebhookRequestReader.MaxWebhookBodyBytes)]
    public async Task<IActionResult> Receive(string? webhookMode = null)
    {
        var ct = HttpContext.RequestAborted;
        var (payload, error) = await CashfreeWebhookRequestReader.TryReadSignedPayloadAsync(
            Request, Response, ct);
        if (error != null)
            return error;

        return await _processor.ProcessRawAsync(
            payload!.RawBytes,
            payload.Signature,
            payload.Timestamp,
            webhookMode,
            ct);
    }
}
