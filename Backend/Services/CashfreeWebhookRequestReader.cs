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
    private static readonly TimeSpan MaxFutureTimestampSkew = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DefaultMaxWebhookAge = TimeSpan.FromMinutes(15);

    public sealed record SignedWebhookPayload(byte[] RawBytes, string Signature, string Timestamp)
    {
        public string? WebhookVersion { get; init; }
        public string? IdempotencyKey { get; init; }
        public string? Attempt { get; init; }
    }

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

        var webhookVersion = ReadOptionalHeader(request.Headers["x-webhook-version"], 40, out var versionError);
        if (versionError)
            return (null, new BadRequestObjectResult(new { message = "Invalid x-webhook-version header." }));

        var idempotencyKey = ReadOptionalHeader(request.Headers["x-idempotency-key"], 150, out var idemError);
        if (idemError)
            return (null, new BadRequestObjectResult(new { message = "Invalid x-idempotency-key header." }));

        var attempt = ReadOptionalHeader(request.Headers["x-webhook-attempt"], 20, out var attemptError);
        if (attemptError)
            return (null, new BadRequestObjectResult(new { message = "Invalid x-webhook-attempt header." }));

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

        return (new SignedWebhookPayload(body.ToArray(), signature, timestamp)
        {
            WebhookVersion = webhookVersion,
            IdempotencyKey = idempotencyKey,
            Attempt = attempt
        }, null);
    }

    public static bool TryValidateWebhookTimestamp(
        string? timestamp,
        DateTimeOffset? utcNow = null,
        TimeSpan? maxAge = null)
    {
        if (string.IsNullOrWhiteSpace(timestamp))
            return false;

        if (timestamp.Length > 20 || !string.Equals(timestamp, timestamp.Trim(), StringComparison.Ordinal))
            return false;

        if (!long.TryParse(timestamp, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var rawEpoch) || rawEpoch <= 0)
            return false;

        DateTimeOffset eventTime;
        try
        {
            eventTime = rawEpoch >= 100_000_000_000L
                ? DateTimeOffset.FromUnixTimeMilliseconds(rawEpoch)
                : DateTimeOffset.FromUnixTimeSeconds(rawEpoch);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        var now = utcNow ?? DateTimeOffset.UtcNow;
        if (eventTime > now.Add(MaxFutureTimestampSkew))
            return false;

        var allowedAge = maxAge ?? DefaultMaxWebhookAge;
        if (eventTime < now.Subtract(allowedAge))
            return false;

        return true;
    }

    public static bool TryDecodeCanonicalSignature(string? signature, out byte[] signatureBytes)
    {
        signatureBytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(signature) || signature.Length > 256)
            return false;

        if (!string.Equals(signature, signature.Trim(), StringComparison.Ordinal))
            return false;

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(signature);
        }
        catch (FormatException)
        {
            return false;
        }

        if (decoded.Length != 32)
            return false;

        if (!string.Equals(Convert.ToBase64String(decoded), signature, StringComparison.Ordinal))
            return false;

        signatureBytes = decoded;
        return true;
    }

    public static bool VerifyHmacSignature(
        byte[] rawBody,
        string timestamp,
        string signature,
        string secret)
    {
        if (rawBody == null || rawBody.Length == 0 ||
            string.IsNullOrWhiteSpace(timestamp) ||
            string.IsNullOrWhiteSpace(secret) ||
            !TryDecodeCanonicalSignature(signature, out var provided))
            return false;

        var timestampBytes = System.Text.Encoding.UTF8.GetBytes(timestamp);
        var keyBytes = System.Text.Encoding.UTF8.GetBytes(secret);
        var payloadToSign = new byte[timestampBytes.Length + rawBody.Length];
        try
        {
            Buffer.BlockCopy(timestampBytes, 0, payloadToSign, 0, timestampBytes.Length);
            Buffer.BlockCopy(rawBody, 0, payloadToSign, timestampBytes.Length, rawBody.Length);
            var computed = System.Security.Cryptography.HMACSHA256.HashData(keyBytes, payloadToSign);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(computed, provided);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(keyBytes);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(payloadToSign);
        }
    }

    // Cashfree webhook payloads use "type" historically and can carry "event_type"
    // on v2026-01-01 deliveries; reject conflicting values when both are present.
    public static bool TryReadEventType(System.Text.Json.JsonElement root, out string eventType)
    {
        eventType = string.Empty;
        if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
            return false;

        string? typeProp = null;
        if (root.TryGetProperty("type", out var t))
        {
            if (t.ValueKind != System.Text.Json.JsonValueKind.String)
                return false;
            typeProp = t.GetString()?.Trim();
        }

        string? eventTypeProp = null;
        if (root.TryGetProperty("event_type", out var et))
        {
            if (et.ValueKind != System.Text.Json.JsonValueKind.String)
                return false;
            eventTypeProp = et.GetString()?.Trim();
        }

        if (!string.IsNullOrWhiteSpace(typeProp) &&
            !string.IsNullOrWhiteSpace(eventTypeProp) &&
            !string.Equals(typeProp, eventTypeProp, StringComparison.Ordinal))
            return false;

        var resolved = !string.IsNullOrWhiteSpace(typeProp) ? typeProp : eventTypeProp;
        if (string.IsNullOrWhiteSpace(resolved) || resolved.Length > 100)
            return false;

        eventType = resolved;
        return true;
    }

    public static bool IsSyntheticTestEvent(System.Text.Json.JsonElement root, string eventType)
    {
        if (string.Equals(eventType, "TEST", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(eventType, "WEBHOOK_TEST", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(eventType, "PING", StringComparison.OrdinalIgnoreCase) ||
            eventType.Contains("TEST_WEBHOOK", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!root.TryGetProperty("data", out var data) ||
            data.ValueKind != System.Text.Json.JsonValueKind.Object)
            return false;

        if (data.TryGetProperty("test", out var testFlag) &&
            testFlag.ValueKind == System.Text.Json.JsonValueKind.True)
            return true;

        return !data.EnumerateObject().MoveNext();
    }

    private static string? ReadOptionalHeader(Microsoft.Extensions.Primitives.StringValues values, int maxLength, out bool invalid)
    {
        invalid = false;
        if (values.Count == 0)
            return null;
        if (values.Count > 1)
        {
            invalid = true;
            return null;
        }
        var value = values.ToString().Trim();
        if (value.Length > maxLength)
        {
            invalid = true;
            return null;
        }
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
