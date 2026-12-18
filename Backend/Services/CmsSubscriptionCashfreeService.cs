using System;
using System.Linq;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace AuthDemo.Services;

// CMS subscription PG transport. Callers must authorize the purchase scope and persist
// order/refund IDs and idempotency keys before sending remote mutations.
public sealed class CmsSubscriptionCashfreeService
{
    private const string ApiVersion = "2023-08-01";
    private readonly IHttpClientFactory _factory;
    private readonly AppDbContext _db;
    private readonly CashfreeCredentialStore _store;
    private readonly PaymentMerchantRouter _merchantRouter;
    private readonly IConfiguration? _configuration;

    public CmsSubscriptionCashfreeService(IHttpClientFactory factory,
        AppDbContext db, CashfreeCredentialStore store,
        PaymentMerchantRouter? merchantRouter = null,
        IConfiguration? configuration = null)
    {
        _factory = factory;
        _db = db;
        _store = store;
        _merchantRouter = merchantRouter ?? new PaymentMerchantRouter(db, store);
        _configuration = configuration;
    }

    // New payments use the enabled, verified CMS owner configuration.
    // Historical operations always use the credential pinned to the purchase.
    private async Task<CashfreeMerchantCredential> ResolveAsync(string mode, int? credentialId, bool newPayment, CancellationToken ct)
    {
        if (!PaymentModePolicy.IsValidMode(mode))
            throw new ArgumentException("Invalid CMS merchant context.");

        if (newPayment)
        {
            var (merchant, credential) = await _merchantRouter.GetSubscriptionMerchantContextAsync(ct);
            if (!PaymentModePolicy.IsModeAllowed(mode, merchant.Mode) ||
                !PaymentModePolicy.IsModeAllowed(mode, credential.Mode))
                throw new InvalidOperationException("CMS merchant mode changed. Review the purchase before retrying.");

            // Never silently replace the credential already pinned to an order.
            if (credentialId.HasValue && credentialId.Value != credential.Id)
                throw new InvalidOperationException("CMS merchant credential changed. Reconcile the original purchase before retrying.");

            return credential;
        }

        if (credentialId is null or <= 0)
            throw new InvalidOperationException("Original credential ID is required.");

        return await _merchantRouter.GetHistoricalSubscriptionCredentialAsync(
            credentialId.Value, mode, ct);
    }

    private async Task<JsonElement> SendAsync(CashfreeMerchantCredential c,
        HttpMethod method, string path, object? body, Guid? idempotencyKey,
        CancellationToken ct)
    {
        // Select the endpoint from the verified, stored credential, never a global mode.
        var baseUrl = PaymentModePolicy.GetGatewayBaseUrl(c.Mode);
        using var client = _factory.CreateClient("CashfreePG");
        client.Timeout = TimeSpan.FromSeconds(30);
        using var request = new HttpRequestMessage(method, new Uri(new Uri(baseUrl), path));
        request.Headers.Add("x-api-version", ApiVersion);
        if (!_store.TryDecryptCredentials(c.EncryptedAppId, c.EncryptedSecretKey,
                out var appId, out var secretKey))
            throw new InvalidOperationException("Stored CMS Cashfree credentials could not be decrypted.");
        request.Headers.Add("x-client-id", appId);
        request.Headers.Add("x-client-secret", secretKey);
        if (idempotencyKey.HasValue) request.Headers.Add("x-idempotency-key", idempotencyKey.Value.ToString());
        if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Cashfree request failed (HTTP {(int)response.StatusCode}). Reconcile uncertain mutations before retrying.");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.Clone();
    }

    private static string Id(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 150 ||
            !System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[a-zA-Z0-9_-]+\z"))
            throw new ArgumentException("Invalid gateway ID.");
        return Uri.EscapeDataString(value);
    }
    private static string Text(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var v))
            throw new InvalidOperationException($"Missing Cashfree field: {name}.");
        if (v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())) return v.GetString()!;
        if (v.ValueKind == JsonValueKind.Number) return v.GetRawText();
        throw new InvalidOperationException($"Invalid Cashfree field: {name}.");
    }
    private static void Amount(decimal amount)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
            throw new ArgumentOutOfRangeException(nameof(amount));
    }
    private static void MutationKey(Guid key)
    {
        if (key == Guid.Empty) throw new ArgumentException("Persisted idempotency key is required.");
    }

    // Persist this ID with the purchase and the stable order/idempotency IDs
    // before making a remote create request. Never expose credentials to clients.
    public async Task<int> GetActiveCredentialIdAsync(string mode, CancellationToken ct = default)
        => (await ResolveAsync(mode, null, true, ct)).Id;

    public sealed record OrderResult(string GatewayOrderId, string CfOrderId,
        string PaymentSessionId, int CashfreeCredentialId);
    public sealed record PaymentResult(string PaymentId, string OrderId,
        decimal Amount, string Currency, string Status)
    {
        public bool Captured => Status == "SUCCESS";
    }

    public async Task<OrderResult> CreateOrderWithCredentialAsync(string mode, decimal amount, string orderId, string customerId,
        string customerPhone, Guid idempotencyKey, int credentialId,
        CancellationToken ct = default)
    {
        Amount(amount); MutationKey(idempotencyKey);
        if (credentialId <= 0) throw new ArgumentOutOfRangeException(nameof(credentialId));
        if (string.IsNullOrWhiteSpace(orderId) || orderId.Length < 3 || orderId.Length > 45 ||
            !System.Text.RegularExpressions.Regex.IsMatch(orderId, @"\A[a-zA-Z0-9_-]+\z") ||
            string.IsNullOrWhiteSpace(customerId) || string.IsNullOrWhiteSpace(customerPhone))
            throw new ArgumentException("Valid order and customer details are required.");
        var c = await ResolveAsync(mode, credentialId, true, ct);
        var payload = PaymentModePolicy.BuildCashfreeOrderPayload(
            orderId, amount, customerId, customerPhone, _configuration);
        var result = await SendAsync(c, HttpMethod.Post, "orders", payload, idempotencyKey, ct);
        if (Text(result, "order_id") != orderId || result.GetProperty("order_amount").GetDecimal() != amount ||
            Text(result, "order_currency") != "INR")
            throw new InvalidOperationException("Order response mismatch; reconcile before retrying.");
        return ReadPayableOrder(result, orderId, amount, c.Id);
    }

    // A payment session is only usable for the original, currently payable order.
    // Never infer that an expired, paid or unknown order can accept another payment.
    private static OrderResult ReadPayableOrder(JsonElement order, string orderId,
        decimal expectedAmount, int credentialId)
    {
        Amount(expectedAmount);
        if (Text(order, "order_id") != orderId ||
            Text(order, "order_currency") != "INR" ||
            order.GetProperty("order_amount").GetDecimal() != expectedAmount)
            throw new InvalidOperationException("Order details do not match the purchase.");
        if (Text(order, "order_status") != "ACTIVE")
            throw new InvalidOperationException("Order is not payable. Verify or reconcile it before retrying.");
        var cfOrderId = Text(order, "cf_order_id");
        var session = Text(order, "payment_session_id");
        if (cfOrderId.Length > 150 || session.Length > 2048 ||
            order.GetProperty("payment_session_id").ValueKind != JsonValueKind.String)
            throw new InvalidOperationException("Invalid order or payment session identity.");
        return new OrderResult(orderId, cfOrderId, session, credentialId);
    }

    // Read-only recovery. Callers must verify Admin/clinic ownership and compare
    // the returned provider order ID against the pinned local purchase before saving.
    // An unsuccessful lookup never creates a replacement order or changes payment state.
    public async Task<OrderResult> RecoverPaymentSessionAsync(string mode,
        string orderId, decimal expectedAmount, int credentialId,
        string? expectedCfOrderId = null, CancellationToken ct = default)
    {
        Amount(expectedAmount);
        var order = await FetchOrderAsync(mode, orderId, credentialId, ct);
        var result = ReadPayableOrder(order, orderId, expectedAmount, credentialId);
        if (!string.IsNullOrWhiteSpace(expectedCfOrderId) &&
            result.CfOrderId != expectedCfOrderId)
            throw new InvalidOperationException("Provider order identity mismatch. Manual reconciliation required.");
        return result;
    }

    public async Task<JsonElement> FetchOrderAsync(string mode,
        string orderId, int credentialId, CancellationToken ct = default)
    {
        var c = await ResolveAsync(mode, credentialId, false, ct);
        var result = await SendAsync(c, HttpMethod.Get, $"orders/{Id(orderId)}", null, null, ct);
        if (Text(result, "order_id") != orderId) throw new InvalidOperationException("Order identity mismatch.");
        if (Text(result, "order_currency") != "INR")
            throw new InvalidOperationException("Unexpected order currency.");
        Amount(result.GetProperty("order_amount").GetDecimal());
        _ = Text(result, "order_status");
        _ = Text(result, "cf_order_id");
        return result;
    }

    public async Task<PaymentResult> FetchPaymentAsync(string mode,
        string orderId, string paymentId, int credentialId, CancellationToken ct = default)
    {
        var c = await ResolveAsync(mode, credentialId, false, ct);
        var p = await SendAsync(c, HttpMethod.Get, $"orders/{Id(orderId)}/payments/{Id(paymentId)}", null, null, ct);
        if (Text(p, "order_id") != orderId || Text(p, "cf_payment_id") != paymentId)
            throw new InvalidOperationException("Payment identity mismatch.");
        var amount = p.GetProperty("payment_amount").GetDecimal();
        // Failed attempts may report zero; successful payments must be positive.
        if (amount < 0 || decimal.Round(amount, 2) != amount ||
            (Text(p, "payment_status") == "SUCCESS" && amount == 0))
            throw new InvalidOperationException("Invalid payment amount.");
        return new(paymentId, orderId, amount, Text(p, "payment_currency"), Text(p, "payment_status"));
    }

    public async Task<JsonElement> FetchOrderPaymentsAsync(string mode,
        string orderId, int credentialId, CancellationToken ct = default)
    {
        var c = await ResolveAsync(mode, credentialId, false, ct);
        var result = await SendAsync(c, HttpMethod.Get, $"orders/{Id(orderId)}/payments", null, null, ct);
        if (result.ValueKind != JsonValueKind.Array || result.EnumerateArray().Any(p => Text(p, "order_id") != orderId))
            throw new InvalidOperationException("Invalid order payments response.");
        return result;
    }

    public async Task<bool> VerifyCapturedOrderPaymentAsync(string mode,
        string gatewayOrderId, string gatewayPaymentId, decimal expectedAmount,
        int credentialId, CancellationToken ct = default)
    {
        Amount(expectedAmount);
        var order = await FetchOrderAsync(mode, gatewayOrderId, credentialId, ct);
        if (Text(order, "order_status") != "PAID" ||
            Text(order, "order_currency") != "INR" ||
            order.GetProperty("order_amount").GetDecimal() != expectedAmount)
            return false;
        var p = await FetchPaymentAsync(mode, gatewayOrderId, gatewayPaymentId, credentialId, ct);
        return Text(order, "order_status") == "PAID" && Text(order, "order_currency") == "INR" &&
            order.GetProperty("order_amount").GetDecimal() == expectedAmount &&
            p.Captured && p.Currency == "INR" && p.Amount == expectedAmount;
    }

    // Used by verification and recovery when checkout does not return a payment ID.
    public async Task<PaymentResult?> FindSuccessfulPaymentAsync(string mode,
        string orderId, decimal expectedAmount, int credentialId, CancellationToken ct = default)
    {
        Amount(expectedAmount);
        var payments = await FetchOrderPaymentsAsync(mode, orderId, credentialId, ct);
        var successful = payments.EnumerateArray()
            .Where(x => Text(x, "payment_status") == "SUCCESS").ToArray();
        if (successful.Length == 0)
        {
            // A paid order with no visible successful payment is inconsistent,
            // not evidence that the customer should pay again.
            var order = await FetchOrderAsync(mode, orderId, credentialId, ct);
            if (order.GetProperty("order_amount").GetDecimal() != expectedAmount ||
                Text(order, "order_status") == "PAID")
                throw new InvalidOperationException("Order requires payment reconciliation.");
            return null;
        }
        if (successful.Length != 1)
            throw new InvalidOperationException("Multiple successful payments require manual review.");
        var id = Text(successful[0], "cf_payment_id");
        if (!await VerifyCapturedOrderPaymentAsync(mode, orderId, id, expectedAmount, credentialId, ct))
            throw new InvalidOperationException("Successful payment does not match the expected purchase.");
        return new PaymentResult(id, orderId, expectedAmount, "INR", "SUCCESS");
    }

    // rawBody must be the unmodified request bytes; callers must deduplicate events.
    public async Task<bool> VerifyWebhookSignatureAsync(string mode,
        byte[] rawBody, string timestamp, string signature, int credentialId,
        CancellationToken ct = default)
    {
        if (rawBody == null || rawBody.Length == 0 || rawBody.Length > 1024 * 1024 ||
            string.IsNullOrWhiteSpace(timestamp) || timestamp.Length > 20 ||
            string.IsNullOrWhiteSpace(signature) || signature.Length > 256 ||
            signature != signature.Trim() || !PaymentModePolicy.IsValidMode(mode) || credentialId <= 0)
            return false;

        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds) || milliseconds <= 0)
            return false;
        try
        {
            if (DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) > DateTimeOffset.UtcNow.AddMinutes(5))
                return false;
        }
        catch (ArgumentOutOfRangeException) { return false; }

        byte[] received;
        try { received = Convert.FromBase64String(signature); }
        catch (FormatException) { return false; }
        if (received.Length != 32 || Convert.ToBase64String(received) != signature)
            return false;

        var c = await ResolveAsync(mode, credentialId, false, ct);
        if (!c.IsActive && (!c.RetiredAt.HasValue || c.RetiredAt.Value < DateTime.UtcNow.AddDays(-7)))
            return false;

        var ts = Encoding.UTF8.GetBytes(timestamp);
        var data = new byte[ts.Length + rawBody.Length];
        Buffer.BlockCopy(ts, 0, data, 0, ts.Length);
        Buffer.BlockCopy(rawBody, 0, data, ts.Length, rawBody.Length);
        var secret = Encoding.UTF8.GetBytes(_store.DecryptSecretKey(c.EncryptedSecretKey));
        try
        {
            if (secret.Length == 0) return false;
            using var hmac = new HMACSHA256(secret);
            var expected = hmac.ComputeHash(data);
            try { return CryptographicOperations.FixedTimeEquals(expected, received); }
            finally { CryptographicOperations.ZeroMemory(expected); }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            CryptographicOperations.ZeroMemory(data);
        }
    }

    // Callers must reserve refundable balance transactionally before calling.
    // Persist refundId and idempotencyKey before the first request; reconcile uncertain outcomes.
    public async Task<JsonElement> RefundAsync(string mode, string orderId,
        string paymentId, string refundId, decimal amount, string? reason,
        int credentialId, Guid idempotencyKey, CancellationToken ct = default)
    {
        Amount(amount); MutationKey(idempotencyKey); _ = Id(refundId);
        var p = await FetchPaymentAsync(mode, orderId, paymentId, credentialId, ct);
        if (!p.Captured || p.Currency != "INR" || amount > p.Amount)
            throw new InvalidOperationException("Payment is not eligible for refund.");
        // Order-based refunds must not be sent for an ambiguous payment.
        var payments = await FetchOrderPaymentsAsync(mode, orderId, credentialId, ct);
        var successful = payments.EnumerateArray().Where(x => Text(x, "payment_status") == "SUCCESS").ToArray();
        if (successful.Length != 1 || Text(successful[0], "cf_payment_id") != paymentId)
            throw new InvalidOperationException("Ambiguous successful payment; manual review required.");
        var c = await ResolveAsync(mode, credentialId, false, ct);
        var r = await SendAsync(c, HttpMethod.Post, $"orders/{Id(orderId)}/refunds", new
        {
            refund_id = refundId,
            refund_amount = amount,
            refund_note = reason ?? "CMS subscription refund"
        }, idempotencyKey, ct);
        if (Text(r, "order_id") != orderId || Text(r, "refund_id") != refundId ||
            Text(r, "cf_payment_id") != paymentId || r.GetProperty("refund_amount").GetDecimal() != amount)
            throw new InvalidOperationException("Refund response mismatch; manual reconciliation required.");
        return r;
    }

    public async Task<JsonElement> FetchRefundAsync(string mode,
        string orderId, string refundId, int credentialId, CancellationToken ct = default)
    {
        var c = await ResolveAsync(mode, credentialId, false, ct);
        var r = await SendAsync(c, HttpMethod.Get, $"orders/{Id(orderId)}/refunds/{Id(refundId)}", null, null, ct);
        if (Text(r, "order_id") != orderId || Text(r, "refund_id") != refundId)
            throw new InvalidOperationException("Refund identity mismatch.");
        return r;
    }

    public async Task<JsonElement> FetchOrderRefundsAsync(string mode,
        string orderId, int credentialId, CancellationToken ct = default)
    {
        var c = await ResolveAsync(mode, credentialId, false, ct);
        var r = await SendAsync(c, HttpMethod.Get, $"orders/{Id(orderId)}/refunds", null, null, ct);
        if (r.ValueKind != JsonValueKind.Array || r.EnumerateArray().Any(x => Text(x, "order_id") != orderId))
            throw new InvalidOperationException("Invalid refund list.");
        return r;
    }

    // Dispute preflight only: confirm the original CMS purchase using its pinned
    // merchant credential. This does not verify dispute status or any bank debit.
    public async Task<bool> VerifyDisputeOriginalPaymentAsync(
        int purchaseId, string mode, string orderId, string paymentId,
        decimal disputeAmount, int credentialId, CancellationToken ct = default)
    {
        if (purchaseId <= 0 || credentialId <= 0 || !PaymentModePolicy.IsValidMode(mode))
            return false;
        Amount(disputeAmount);
        _ = Id(orderId);
        _ = Id(paymentId);

        var purchase = await _db.SubscriptionPurchases.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == purchaseId, ct);
        if (purchase == null || !purchase.IsGatewayPaymentVerified ||
            purchase.PaymentStatus != "Paid" || purchase.CashfreeCredentialId != credentialId ||
            purchase.GatewayMode != mode || purchase.GatewayOrderId != orderId ||
            purchase.GatewayPaymentId != paymentId || purchase.Amount < disputeAmount)
            return false;

        // FindSuccessfulPaymentAsync also rejects multiple captured attempts.
        var payment = await FindSuccessfulPaymentAsync(mode, orderId,
            purchase.Amount, credentialId, ct);
        if (payment == null || payment.PaymentId != paymentId ||
            !payment.Captured || payment.Currency != "INR")
            return false;

        // Reject local identity changes that happened during gateway lookup.
        return await _db.SubscriptionPurchases.AsNoTracking().AnyAsync(x =>
            x.Id == purchaseId && x.IsGatewayPaymentVerified &&
            x.PaymentStatus == "Paid" && x.CashfreeCredentialId == credentialId &&
            x.GatewayMode == mode && x.GatewayOrderId == orderId &&
            x.GatewayPaymentId == paymentId && x.Amount == purchase.Amount, ct);
    }

    // No guessed endpoint or API version: fail closed until the merchant's
    // documented dispute retrieval contract is available and validated.
    public Task<JsonElement> FetchDisputeAsync(string mode, string disputeId,
        int credentialId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!PaymentModePolicy.IsValidMode(mode) || credentialId <= 0)
            throw new ArgumentException("Invalid original CMS merchant context.");
        _ = Id(disputeId);
        throw new NotSupportedException(
            "Cashfree CMS dispute retrieval contract is not verified.");
    }
}
