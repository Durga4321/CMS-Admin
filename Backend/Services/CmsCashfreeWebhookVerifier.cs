using System;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AuthDemo.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using AuthDemo.Data;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Services;

// =====================================================
// PAYMENTS - CMS CASHFREE WEBHOOK VERIFIER
//
// Verifies CMS owner Cashfree webhooks only.
//
// 1. Validate webhook signature and timestamp.
// 2. Retrieve encrypted CMS owner merchant credentials.
// 3. Separate Test and Live credentials.
// 4. Support recently retired credentials.
// 5. Verify HMAC-SHA256 signature.
// 6. Prevent unauthorized webhook processing.
//
// Hospital merchant credentials are never used here.
// Merchant secrets are retrieved from the database.
// No appsettings.json credential fallback.
// =====================================================

public sealed class CmsCashfreeWebhookVerifier
{
    private readonly AppDbContext _db;
    private readonly IConfiguration? _configuration;
    private readonly IHostEnvironment? _environment;

    private readonly CashfreeCredentialStoreService
        _credentialStore;

    private const int RetiredCredentialGraceDays = 7;

    private const int MaximumFutureClockSkewMinutes = 5;

    // =====================================================
    // PAYMENTS - DEPENDENCY INJECTION
    // =====================================================

    public CmsCashfreeWebhookVerifier(
        AppDbContext db,
        CashfreeCredentialStoreService credentialStore,
        IConfiguration? configuration = null,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _credentialStore = credentialStore;
        _configuration = configuration;
        _environment = environment;
    }

    // =====================================================
    // PAYMENTS - VERIFY CASHFREE WEBHOOK
    //
    // Cashfree sends:
    //
    // x-webhook-signature
    // x-webhook-timestamp
    //
    // Signature calculation:
    //
    // Base64(
    //     HMACSHA256(
    //         timestamp + rawBody,
    //         merchantSecretKey
    //     )
    // )
    //
    // Never deserialize and reserialize the body
    // before verifying the signature.
    // =====================================================

    public bool Verify(
        string rawBody,
        string signature,
        string timestamp,
        string mode)
    {
        // =================================================
        // PAYMENTS - VALIDATE REQUEST INPUT
        // =================================================

        if (string.IsNullOrWhiteSpace(rawBody) ||
            string.IsNullOrWhiteSpace(signature) ||
            string.IsNullOrWhiteSpace(timestamp))
        {
            return false;
        }

        if (!IsFinancialEnvironmentAllowed(mode))
            return false;

        if (rawBody.Length > 1048576 || Encoding.UTF8.GetByteCount(rawBody) > 1048576 ||
            signature.Length > 256 ||
            timestamp.Length > 20)
        {
            return false;
        }

        // Do not silently normalize signed values.

        if (signature != signature.Trim() ||
            timestamp != timestamp.Trim())
        {
            return false;
        }

        // =================================================
        // PAYMENTS - VALIDATE CASHFREE TIMESTAMP
        // =================================================

        if (!TryValidateTimestamp(timestamp))
            return false;

        // =================================================
        // PAYMENTS - DECODE BASE64 SIGNATURE
        // =================================================

        byte[] received;

        try
        {
            received = Convert.FromBase64String(signature);
        }
        catch (FormatException)
        {
            return false;
        }

        // SHA256 signatures must contain exactly 32 bytes.

        if (received.Length != 32)
            return false;

        // Reject noncanonical Base64 representations.

        if (!string.Equals(
                Convert.ToBase64String(received),
                signature,
                StringComparison.Ordinal))
        {
            return false;
        }

        // =================================================
        // PAYMENTS - RETIRED CREDENTIAL GRACE PERIOD
        //
        // Recently retired merchant credentials may still
        // be needed to verify delayed webhook deliveries.
        //
        // Only credentials belonging to the CMS owner
        // and matching the server-selected gateway mode
        // are eligible.
        // =================================================

        var gracePeriodStart = DateTime.UtcNow
            .AddDays(-RetiredCredentialGraceDays);

        // =================================================
        // PAYMENTS - LOAD CMS CASHFREE CREDENTIALS
        // =================================================

        // For payment and refund notifications matching a local CMS purchase,
        // authenticate against the credential pinned to that purchase (while
        // allowing unknown/cross-flow/test webhooks to authenticate against
        // active/grace-period CMS credentials so no pre-signature oracle exists).
        int? pinnedCredentialId = null;
        try
        {
            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (!CashfreeWebhookRequestReader.TryReadEventType(root, out var type)) return false;
            if (type == "PAYMENT_SUCCESS_WEBHOOK" || type == "REFUND_STATUS_WEBHOOK")
            {
                if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object &&
                    data.TryGetProperty(type == "PAYMENT_SUCCESS_WEBHOOK" ? "order" : "refund", out var entity) &&
                    entity.ValueKind == JsonValueKind.Object)
                {
                    var orderId = ReadId(entity, "order_id");
                    if (!string.IsNullOrWhiteSpace(orderId))
                    {
                        if (orderId.Length > 150 || orderId != orderId.Trim())
                            return false;

                        var purchases = _db.SubscriptionPurchases.AsNoTracking()
                            .Where(x => x.GatewayOrderId == orderId && x.GatewayMode == mode &&
                                x.CashfreeCredentialId > 0 && x.RazorpayCredentialId == null)
                            .Select(x => new { x.GatewayOrderId, x.GatewayMode, x.CashfreeCredentialId })
                            .Take(2).ToList();
                        if (purchases.Count > 1) return false;
                        if (purchases.Count == 1)
                        {
                            if (purchases[0].GatewayOrderId != orderId || purchases[0].GatewayMode != mode)
                                return false;
                            pinnedCredentialId = purchases[0].CashfreeCredentialId;
                        }
                    }
                    else if (type == "REFUND_STATUS_WEBHOOK")
                    {
                        var refundId = ReadId(entity, "refund_id");
                        if (!string.IsNullOrWhiteSpace(refundId))
                        {
                            if (refundId.Length > 150 || refundId != refundId.Trim())
                                return false;

                            var refundMatches = (
                                from r in _db.CmsSubscriptionRefunds.AsNoTracking()
                                join p in _db.SubscriptionPurchases.AsNoTracking()
                                    on r.SubscriptionPurchaseId equals p.Id
                                where r.GatewayRefundId == refundId && r.Mode == mode &&
                                      p.CashfreeCredentialId > 0 && p.RazorpayCredentialId == null
                                select p.CashfreeCredentialId)
                                .Take(2).ToList();
                            if (refundMatches.Count > 1) return false;
                            if (refundMatches.Count == 1)
                                pinnedCredentialId = refundMatches[0];
                        }
                    }
                }
            }
        }
        catch (JsonException) { return false; }

        var now = DateTime.UtcNow;
        var stored = _db.CashfreeMerchantCredentials
            .AsNoTracking()
            .Where(x => x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                x.MerchantType == CashfreeMerchantCredential.MerchantTypeCms &&
                x.HospitalId == null && x.Mode == mode && x.IsVerified &&
                (!pinnedCredentialId.HasValue || x.Id == pinnedCredentialId.Value) &&
                ((x.IsActive && x.RetiredAt == null) ||
                 (!x.IsActive && x.RetiredAt.HasValue &&
                  x.RetiredAt.Value >= gracePeriodStart && x.RetiredAt.Value <= now)))
            .OrderByDescending(x => x.IsActive)
            .ThenByDescending(x => x.CreatedAt)
            .ToList();

        // No configured CMS Cashfree credentials.
        //
        // Never fall back to:
        // - Hospital credentials.
        // - Another gateway mode.
        // - appsettings.json merchant secrets.
        // - Historical payment gateway credentials.

        if (stored.Count == 0)
            return false;

        // =================================================
        // PAYMENTS - VERIFY AGAINST ELIGIBLE CREDENTIALS
        // =================================================

        foreach (var credential in stored)
        {
            if (!credential.MatchesHistoricalCmsPayment(mode) || !credential.IsVerified)
                continue;

            string secret;

            try
            {
                // Cashfree PG webhook verification uses
                // the merchant's API secret key.

                secret = _credentialStore.DecryptSecretKey(
                    credential.EncryptedSecretKey);
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException or InvalidOperationException)
            {
                // An invalid encrypted credential must
                // never authorize a webhook.
                //
                // Other eligible credential versions
                // may still be valid.

                continue;
            }

            if (string.IsNullOrWhiteSpace(secret))
                continue;

            // =============================================
            // PAYMENTS - VERIFY WEBHOOK SIGNATURE
            // =============================================

            if (Matches(
                    rawBody,
                    timestamp,
                    received,
                    secret))
            {
                return true;
            }
        }

        // No eligible CMS Cashfree credential could
        // authenticate this webhook.

        return false;
    }

    private bool IsFinancialEnvironmentAllowed(string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, _db, mode, _environment);

    private static string? ReadId(JsonElement entity, string name)
    {
        if (entity.ValueKind != JsonValueKind.Object || !entity.TryGetProperty(name, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    // =====================================================
    // PAYMENTS - VALIDATE CASHFREE WEBHOOK TIMESTAMP
    //
    // Cashfree Payment Gateway uses Unix timestamps
    // in milliseconds.
    //
    // Reject malformed timestamps and timestamps that
    // are excessively ahead of the server clock.
    //
    // Older signed events are allowed to support delayed
    // delivery and legitimate gateway retries.
    //
    // Replay protection is handled by the durable webhook
    // inbox, event uniqueness and idempotent processing.
    // =====================================================

    private static bool TryValidateTimestamp(
        string timestamp) =>
        CashfreeWebhookRequestReader.TryValidateWebhookTimestamp(timestamp);

    // =====================================================
    // PAYMENTS - CASHFREE HMAC-SHA256 VERIFICATION
    //
    // Use the original timestamp string and raw body.
    //
    // Do not:
    // - Change decimal formatting.
    // - Remove whitespace from the JSON body.
    // - Reorder JSON properties.
    // - Deserialize and reserialize the payload.
    // - Add separators between timestamp and body.
    // =====================================================

    private static bool Matches(
        string rawBody,
        string timestamp,
        byte[] received,
        string secret)
    {
        byte[] secretBytes =
            Encoding.UTF8.GetBytes(secret);

        byte[] signedPayload =
            Encoding.UTF8.GetBytes(
                timestamp + rawBody);

        try
        {
            using var hmac =
                new HMACSHA256(secretBytes);

            var expected =
                hmac.ComputeHash(signedPayload);

            try
            {
                // Constant-time comparison prevents
                // timing-based signature comparisons.

                return CryptographicOperations
                    .FixedTimeEquals(
                        expected,
                        received);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(
                    expected);
            }
        }
        finally
        {
            // Clear temporary secret byte buffers.

            CryptographicOperations.ZeroMemory(
                secretBytes);

            CryptographicOperations.ZeroMemory(
                signedPayload);
        }
    }
}