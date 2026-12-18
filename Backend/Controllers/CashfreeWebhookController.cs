using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Controllers;

/// <summary>
/// Unified Cashfree webhook endpoint matching the merchant-configured
/// https://pulseleef.com/api/payments/cashfree/webhook callback in appsettings.Production.json.
/// Validates headers and raw payload once, determines merchant scope cleanly,
/// and delegates to the strict cryptographic CMS or Hospital webhook processor.
/// </summary>
[ApiController]
[Route("api/payments/cashfree")]
public sealed class CashfreeWebhookController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment? _environment;
    private readonly CmsSubscriptionWebhookProcessor _cmsProcessor;
    private readonly HospitalPaymentWebhookService _hospitalWebhookService;
    private readonly HospitalPaymentLinkService _hospitalLinkService;
    private readonly ILogger<CashfreeWebhookController> _logger;

    public CashfreeWebhookController(
        AppDbContext db,
        IConfiguration configuration,
        CmsSubscriptionWebhookProcessor cmsProcessor,
        HospitalPaymentWebhookService hospitalWebhookService,
        HospitalPaymentLinkService hospitalLinkService,
        ILogger<CashfreeWebhookController> logger,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _configuration = configuration;
        _cmsProcessor = cmsProcessor;
        _hospitalWebhookService = hospitalWebhookService;
        _hospitalLinkService = hospitalLinkService;
        _logger = logger;
        _environment = environment;
    }

    [AllowAnonymous]
    [HttpPost("webhook")]
    [HttpPost("webhook/{webhookMode}")]
    [RequestSizeLimit(CashfreeWebhookRequestReader.MaxWebhookBodyBytes)]
    public async Task<IActionResult> Receive(string? webhookMode = null, CancellationToken ct = default)
    {
        var configuredMode = webhookMode ?? PaymentModePolicy.GetConfiguredCashfreeWebhookMode(_configuration);
        if (!PaymentModePolicy.IsValidMode(configuredMode))
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Invalid Cashfree webhook mode configuration."
            });
        }

        if (!PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, _db, configuredMode, _environment))
        {
            _logger.LogWarning("Rejected Cashfree webhook for disallowed environment mode. Mode={Mode}", configuredMode);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                received = false,
                message = PaymentModePolicy.GetEnvironmentMismatchMessage(_configuration, configuredMode, _environment)
            });
        }

        var (payload, error) = await CashfreeWebhookRequestReader.TryReadSignedPayloadAsync(
            Request, Response, ct);
        if (error != null)
            return error;

        var targetScope = await ResolveWebhookScopeAsync(payload!.RawBytes, configuredMode!, ct);
        if (targetScope == WebhookScope.InvalidJson)
        {
            return BadRequest(new { message = "Invalid Cashfree webhook JSON." });
        }

        if (targetScope == WebhookScope.Hospital)
        {
            return await _hospitalWebhookService.ProcessWebhookAsync(
                configuredMode!,
                payload.RawBytes,
                payload.Timestamp,
                payload.Signature,
                _hospitalLinkService,
                ct);
        }

        return await _cmsProcessor.ProcessRawAsync(
            payload.RawBytes,
            payload.Signature,
            payload.Timestamp,
            configuredMode,
            ct);
    }

    private enum WebhookScope
    {
        Cms,
        Hospital,
        InvalidJson
    }

    private async Task<WebhookScope> ResolveWebhookScopeAsync(
        byte[] rawBytes,
        string mode,
        CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return WebhookScope.InvalidJson;

            if (!CashfreeWebhookRequestReader.TryReadEventType(root, out var eventType))
                return WebhookScope.InvalidJson;

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return WebhookScope.Cms;

            if (string.Equals(eventType, "PAYMENT_LINK_EVENT", StringComparison.Ordinal))
            {
                var linkObj = data.TryGetProperty("payment_link", out var nestedLink) &&
                    nestedLink.ValueKind == JsonValueKind.Object
                    ? nestedLink
                    : data;
                var linkId = ReadText(linkObj, "link_id") ?? ReadText(data, "link_id");
                if (!string.IsNullOrWhiteSpace(linkId) &&
                    await _db.HospitalPaymentLinks.AsNoTracking()
                        .AnyAsync(x => x.Provider == "Cashfree" && x.Mode == mode && x.GatewayLinkId == linkId && x.CashfreeCredentialId > 0, ct))
                    return WebhookScope.Hospital;

                return WebhookScope.Hospital;
            }

            var orderId = data.TryGetProperty("order", out var orderObj) && orderObj.ValueKind == JsonValueKind.Object
                ? ReadText(orderObj, "order_id")
                : null;

            if (data.TryGetProperty("refund", out var refundObj) && refundObj.ValueKind == JsonValueKind.Object)
            {
                orderId ??= ReadText(refundObj, "order_id");
                var refundId = ReadText(refundObj, "refund_id");

                if (!string.IsNullOrWhiteSpace(refundId))
                {
                    if (await _db.HospitalPaymentRefunds.AsNoTracking()
                        .AnyAsync(x => x.GatewayRefundId == refundId && x.Mode == mode, ct))
                        return WebhookScope.Hospital;

                    if (await _db.CmsSubscriptionRefunds.AsNoTracking()
                        .AnyAsync(x => x.GatewayRefundId == refundId && x.Mode == mode, ct))
                        return WebhookScope.Cms;
                }

                if (!string.IsNullOrWhiteSpace(orderId))
                {
                    if (await _db.HospitalPaymentOrders.AsNoTracking()
                        .AnyAsync(x => x.GatewayOrderId == orderId && x.Mode == mode && x.CashfreeCredentialId > 0, ct))
                        return WebhookScope.Hospital;

                    if (await _db.SubscriptionPurchases.AsNoTracking()
                        .AnyAsync(x => x.GatewayOrderId == orderId && x.GatewayMode == mode, ct))
                        return WebhookScope.Cms;

                    if (orderId.StartsWith("cms-", StringComparison.OrdinalIgnoreCase))
                        return WebhookScope.Cms;
                }
            }

            if (eventType.StartsWith("DISPUTE_", StringComparison.Ordinal) ||
                eventType.StartsWith("CHARGEBACK_", StringComparison.Ordinal))
            {
                var disputeData = data.TryGetProperty("dispute", out var nested) &&
                    nested.ValueKind == JsonValueKind.Object ? nested : data;
                var disputeId = ReadText(disputeData, "dispute_id");
                var disputeOrderId = orderId ?? ReadText(disputeData, "order_id");
                var paymentId = ReadText(disputeData, "cf_payment_id");

                if (!string.IsNullOrWhiteSpace(disputeId) &&
                    await _db.HospitalPaymentDisputes.AsNoTracking()
                        .AnyAsync(x => x.Provider == "Cashfree" && x.Mode == mode && x.GatewayDisputeId == disputeId, ct))
                    return WebhookScope.Hospital;

                if (!string.IsNullOrWhiteSpace(paymentId) &&
                    await _db.HospitalPaymentTransactions.AsNoTracking()
                        .AnyAsync(x => x.Mode == mode && x.Status == "Captured" && x.GatewayPaymentId == paymentId, ct))
                    return WebhookScope.Hospital;

                if (!string.IsNullOrWhiteSpace(disputeOrderId))
                {
                    if (await _db.HospitalPaymentOrders.AsNoTracking()
                        .AnyAsync(x => x.GatewayOrderId == disputeOrderId && x.Mode == mode && x.CashfreeCredentialId > 0, ct))
                        return WebhookScope.Hospital;

                    if (await _db.SubscriptionPurchases.AsNoTracking()
                        .AnyAsync(x => x.GatewayOrderId == disputeOrderId && x.GatewayMode == mode, ct))
                        return WebhookScope.Cms;

                    if (disputeOrderId.StartsWith("cms-", StringComparison.OrdinalIgnoreCase))
                        return WebhookScope.Cms;
                }

                return WebhookScope.Cms;
            }

            if (!string.IsNullOrWhiteSpace(orderId))
            {
                if (await _db.HospitalPaymentOrders.AsNoTracking()
                    .AnyAsync(x => x.GatewayOrderId == orderId && x.Mode == mode && x.CashfreeCredentialId > 0, ct))
                    return WebhookScope.Hospital;

                if (await _db.SubscriptionPurchases.AsNoTracking()
                    .AnyAsync(x => x.GatewayOrderId == orderId && x.GatewayMode == mode, ct))
                    return WebhookScope.Cms;

                if (orderId.StartsWith("cms-", StringComparison.OrdinalIgnoreCase))
                    return WebhookScope.Cms;
            }

            return WebhookScope.Cms;
        }
        catch (JsonException)
        {
            return WebhookScope.InvalidJson;
        }
    }

    private static string? ReadText(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var val))
            return null;
        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString(),
            JsonValueKind.Number => val.GetRawText(),
            _ => null
        };
    }
}
