using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AuthDemo.Services;

/// <summary>
/// Shared helper for validating Cashfree webhook headers and buffering the
/// unmodified request body bytes within the configured size limit.
/// </summary>
public static class CashfreeWebhookRequestReader
{
    public const int MaxWebhookBodyBytes = 1024 * 1024;

    public sealed record SignedWebhookPayload(byte[] RawBytes, string Signature, string Timestamp);

    public static async Task<(SignedWebhookPayload? Payload, IActionResult? ErrorResult)> TryReadSignedPayloadAsync(
        HttpRequest request,
        HttpResponse response,
        CancellationToken ct)
    {
        response.Headers["Cache-Control"] = "no-store";

        var signatures = request.Headers["x-webhook-signature"];
        var timestamps = request.Headers["x-webhook-timestamp"];
        if (signatures.Count != 1 || timestamps.Count != 1)
        {
            return (null, new UnauthorizedObjectResult(new
            {
                message = "Exactly one signature and timestamp are required."
            }));
        }

        var signature = signatures.ToString();
        var timestamp = timestamps.ToString();
        if (string.IsNullOrWhiteSpace(signature) || string.IsNullOrWhiteSpace(timestamp))
        {
            return (null, new UnauthorizedObjectResult(new
            {
                message = "Missing Cashfree signature or timestamp."
            }));
        }

        if (request.ContentLength > MaxWebhookBodyBytes)
            return (null, new StatusCodeResult(StatusCodes.Status413PayloadTooLarge));

        using var body = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            if (body.Length + read > MaxWebhookBodyBytes)
                return (null, new StatusCodeResult(StatusCodes.Status413PayloadTooLarge));
            body.Write(buffer, 0, read);
        }

        return (new SignedWebhookPayload(body.ToArray(), signature, timestamp), null);
    }
}
