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
using Microsoft.Extensions.Logging;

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
    private readonly ILogger<CmsSubscriptionCashfreeService>? _logger;

    public CmsSubscriptionCashfreeService(IHttpClientFactory factory,
        AppDbContext db, CashfreeCredentialStore store,
        PaymentMerchantRouter? merchantRouter = null,
        IConfiguration? configuration = null,
        ILogger<CmsSubscriptionCashfreeService>? logger = null)
    {
        _factory = factory;
        _db = db;
        _store = store;
        _merchantRouter = merchantRouter ?? new PaymentMerchantRouter(db, store);
        _configuration = configuration;
        _logger = logger;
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
    public sealed record OrderInspectionResult(
        string OrderId,
        string OrderStatus,
        string? CfOrderId,
        string? PaymentSessionId,
        bool CanReuseActive,
        bool CanReplaceTerminalUnpaid,
        bool HasSuccessfulPayment,
        bool HasPendingOrUncertainPayment,
        bool IsTerminationPending,
        string? SuccessfulPaymentId,
        string? ConflictReason,
        string? GatewayTransactionStatus = null,
        IReadOnlyList<string>? TransactionStatuses = null);

    // Cashfree confirmed terminal unsuccessful payment_status values.
    private static readonly HashSet<string> TerminalUnsuccessfulPaymentStatuses = new(StringComparer.Ordinal)
    {
        "FAILED",
        "USER_DROPPED",
        "CANCELLED",
        "VOID"
    };

    // Cashfree abandoned / uninitiated checkout payment_status values (e.g., QR generated and closed
    // without completing authorization — surfaces as "Incomplete" in Cashfree Merchant Dashboard).
    private static readonly HashSet<string> UninitiatedOrAbandonedPaymentStatuses = new(StringComparer.Ordinal)
    {
        "NOT_ATTEMPTED",
        "INCOMPLETE"
    };

    private static string? OptionalText(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var v))
            return null;
        if (v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()))
            return v.GetString();
        if (v.ValueKind == JsonValueKind.Number)
            return v.GetRawText();
        return null;
    }

    private sealed record OrderPaymentEvaluation(
        bool HasSuccessful,
        bool HasPendingOrUncertain,
        string? SuccessfulPaymentId,
        string? LatestTransactionStatus,
        IReadOnlyList<string> TransactionStatuses,
        string? ConflictReason);

    private static OrderPaymentEvaluation EvaluateOrderPayments(
        JsonElement payments, string orderId, decimal expectedAmount)
    {
        if (payments.ValueKind != JsonValueKind.Array)
        {
            return new(
                false,
                true,
                null,
                "UNKNOWN",
                Array.Empty<string>(),
                "Unexpected order payments response from Cashfree; check payment status before retrying.");
        }

        var all = payments.EnumerateArray().ToArray();
        var statuses = all
            .Select(p => (OptionalText(p, "payment_status") ?? string.Empty).Trim().ToUpperInvariant())
            .Select(s => string.IsNullOrEmpty(s) ? "UNKNOWN" : s)
            .ToArray();

        var successful = all
            .Where(p => string.Equals((OptionalText(p, "payment_status") ?? "").Trim(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (successful.Length > 0)
        {
            if (successful.Length != 1)
            {
                return new(true, false, null, "SUCCESS", statuses,
                    "Multiple successful payment attempts found on this order; manual reconciliation required.");
            }

            var p = successful[0];
            var payId = OptionalText(p, "cf_payment_id");
            var payCurrency = OptionalText(p, "payment_currency");
            var hasAmount = p.TryGetProperty("payment_amount", out var amtEl) && amtEl.ValueKind == JsonValueKind.Number &&
                            amtEl.TryGetDecimal(out var payAmt) && payAmt == expectedAmount;
            if (string.IsNullOrWhiteSpace(payId) || payCurrency != "INR" || !hasAmount || OptionalText(p, "order_id") != orderId)
            {
                return new(true, false, null, "SUCCESS", statuses,
                    "Successful payment amount or identity mismatch; manual reconciliation required.");
            }

            return new(true, false, payId, "SUCCESS", statuses,
                "Order already has a successful payment at Cashfree.");
        }

        var blockingStatus = statuses.FirstOrDefault(status =>
            !TerminalUnsuccessfulPaymentStatuses.Contains(status) &&
            !UninitiatedOrAbandonedPaymentStatuses.Contains(status));

        if (blockingStatus != null)
        {
            var conflictMessage = blockingStatus == "PENDING"
                ? "A Cashfree payment attempt is currently pending bank confirmation. Check payment status before retrying."
                : $"An unresolved Cashfree payment attempt (status: {blockingStatus}) exists for this order. Reconcile before restarting.";
            return new(false, true, null, blockingStatus, statuses, conflictMessage);
        }

        var summaryStatus = statuses.Length == 0
            ? "NONE"
            : statuses[^1];

        return new(false, false, null, summaryStatus, statuses, null);
    }

    /// <summary>
    /// Inspects an existing CMS Cashfree order and its payment attempts using the pinned credential,
    /// separating Cashfree order status, individual payment attempt statuses, and local purchase state.
    /// Allows resuming ACTIVE orders when attempts are empty, uninitiated (NOT_ATTEMPTED / INCOMPLETE),
    /// or confirmed terminal unsuccessful (FAILED / USER_DROPPED / CANCELLED / VOID).
    /// Blocks replacement or reuse when SUCCESS or genuine PENDING / uncertain attempts exist.
    /// </summary>
    public async Task<OrderInspectionResult> InspectOrderForResumeOrRestartAsync(
        string mode,
        string orderId,
        decimal expectedAmount,
        int credentialId,
        bool restartRequested,
        Guid? terminationIdempotencyKey = null,
        CancellationToken ct = default)
    {
        Amount(expectedAmount);
        _ = Id(orderId);
        var c = await ResolveAsync(mode, credentialId, false, ct);

        var remoteOrder = await FetchOrderAsync(mode, orderId, credentialId, ct);
        if (Text(remoteOrder, "order_id") != orderId ||
            Text(remoteOrder, "order_currency") != "INR" ||
            remoteOrder.GetProperty("order_amount").GetDecimal() != expectedAmount)
        {
            throw new InvalidOperationException("Gateway order identity, amount, or currency mismatch.");
        }

        var orderStatus = Text(remoteOrder, "order_status").Trim().ToUpperInvariant();
        var cfOrderId = Text(remoteOrder, "cf_order_id");
        var sessionId = OptionalText(remoteOrder, "payment_session_id");

        var paymentsBefore = await FetchOrderPaymentsAsync(mode, orderId, credentialId, ct);
        var evalBefore = EvaluateOrderPayments(paymentsBefore, orderId, expectedAmount);

        _logger?.LogInformation(
            "Cashfree order inspected. OrderId={OrderId}, GatewayOrderStatus={GatewayOrderStatus}, TransactionStatuses={TransactionStatuses}, LatestTransactionStatus={LatestTransactionStatus}, RestartRequested={RestartRequested}, HasSession={HasSession}",
            orderId,
            orderStatus,
            evalBefore.TransactionStatuses.Count == 0 ? "NONE" : string.Join(",", evalBefore.TransactionStatuses),
            evalBefore.LatestTransactionStatus,
            restartRequested,
            !string.IsNullOrWhiteSpace(sessionId));

        if (evalBefore.HasSuccessful)
        {
            return new(orderId, orderStatus, cfOrderId, sessionId,
                CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                HasSuccessfulPayment: true, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                SuccessfulPaymentId: evalBefore.SuccessfulPaymentId, ConflictReason: evalBefore.ConflictReason,
                GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
                TransactionStatuses: evalBefore.TransactionStatuses);
        }

        if (evalBefore.HasPendingOrUncertain)
        {
            return new(orderId, orderStatus, cfOrderId, sessionId,
                CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                HasSuccessfulPayment: false, HasPendingOrUncertainPayment: true, IsTerminationPending: false,
                SuccessfulPaymentId: null, ConflictReason: evalBefore.ConflictReason,
                GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
                TransactionStatuses: evalBefore.TransactionStatuses);
        }

        if (orderStatus == "PAID")
        {
            return new(orderId, orderStatus, cfOrderId, sessionId,
                CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                HasSuccessfulPayment: true, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                SuccessfulPaymentId: null, ConflictReason: "Order status is PAID at Cashfree; reconcile before retrying.",
                GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
                TransactionStatuses: evalBefore.TransactionStatuses);
        }

        if (orderStatus == "TERMINATION_REQUESTED")
        {
            return new(orderId, orderStatus, cfOrderId, sessionId,
                CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: true,
                SuccessfulPaymentId: null, ConflictReason: "Order termination is still in progress at Cashfree. Wait for confirmation before creating a replacement order.",
                GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
                TransactionStatuses: evalBefore.TransactionStatuses);
        }

        if (orderStatus is "EXPIRED" or "TERMINATED" or "CANCELLED")
        {
            return new(orderId, orderStatus, cfOrderId, sessionId,
                CanReuseActive: false, CanReplaceTerminalUnpaid: true,
                HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                SuccessfulPaymentId: null, ConflictReason: null,
                GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
                TransactionStatuses: evalBefore.TransactionStatuses);
        }

        if (orderStatus == "ACTIVE")
        {
            if (!restartRequested)
            {
                if (string.IsNullOrWhiteSpace(sessionId))
                {
                    return new(orderId, orderStatus, cfOrderId, null,
                        CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                        HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                        SuccessfulPaymentId: null, ConflictReason: "Active Cashfree order is missing a usable payment session. Request Restart Payment Session or check payment status.",
                        GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
                        TransactionStatuses: evalBefore.TransactionStatuses);
                }

                return new(orderId, orderStatus, cfOrderId, sessionId,
                    CanReuseActive: true, CanReplaceTerminalUnpaid: false,
                    HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                    SuccessfulPaymentId: null, ConflictReason: null,
                    GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
                    TransactionStatuses: evalBefore.TransactionStatuses);
            }

            var mutationKey = terminationIdempotencyKey.HasValue && terminationIdempotencyKey.Value != Guid.Empty
                ? terminationIdempotencyKey.Value
                : Guid.NewGuid();
            var patchResp = await SendAsync(c, HttpMethod.Patch, $"orders/{Id(orderId)}",
                new { order_status = "TERMINATED" }, mutationKey, ct);
            if (Text(patchResp, "order_id") != orderId)
                throw new InvalidOperationException("Order termination response identity mismatch.");

            var confirmed = await FetchOrderAsync(mode, orderId, credentialId, ct);
            var confirmedStatus = Text(confirmed, "order_status").Trim().ToUpperInvariant();
            for (var attempt = 0; confirmedStatus == "TERMINATION_REQUESTED" && attempt < 3; attempt++)
            {
                await Task.Delay(200, ct);
                confirmed = await FetchOrderAsync(mode, orderId, credentialId, ct);
                confirmedStatus = Text(confirmed, "order_status").Trim().ToUpperInvariant();
            }

            var confirmedCfOrderId = Text(confirmed, "cf_order_id");
            var confirmedSessionId = OptionalText(confirmed, "payment_session_id");
            var paymentsAfter = await FetchOrderPaymentsAsync(mode, orderId, credentialId, ct);
            var evalAfter = EvaluateOrderPayments(paymentsAfter, orderId, expectedAmount);

            _logger?.LogInformation(
                "Cashfree order termination verification completed. OrderId={OrderId}, ConfirmedOrderStatus={ConfirmedOrderStatus}, TransactionStatuses={TransactionStatuses}",
                orderId,
                confirmedStatus,
                evalAfter.TransactionStatuses.Count == 0 ? "NONE" : string.Join(",", evalAfter.TransactionStatuses));

            if (evalAfter.HasSuccessful)
            {
                return new(orderId, confirmedStatus, confirmedCfOrderId, confirmedSessionId,
                    CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                    HasSuccessfulPayment: true, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                    SuccessfulPaymentId: evalAfter.SuccessfulPaymentId, ConflictReason: evalAfter.ConflictReason,
                    GatewayTransactionStatus: evalAfter.LatestTransactionStatus,
                    TransactionStatuses: evalAfter.TransactionStatuses);
            }

            if (evalAfter.HasPendingOrUncertain)
            {
                return new(orderId, confirmedStatus, confirmedCfOrderId, confirmedSessionId,
                    CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                    HasSuccessfulPayment: false, HasPendingOrUncertainPayment: true, IsTerminationPending: false,
                    SuccessfulPaymentId: null, ConflictReason: evalAfter.ConflictReason,
                    GatewayTransactionStatus: evalAfter.LatestTransactionStatus,
                    TransactionStatuses: evalAfter.TransactionStatuses);
            }

            if (confirmedStatus == "PAID")
            {
                return new(orderId, confirmedStatus, confirmedCfOrderId, confirmedSessionId,
                    CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                    HasSuccessfulPayment: true, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                    SuccessfulPaymentId: null, ConflictReason: "Order status became PAID during termination; reconcile instead of replacing.",
                    GatewayTransactionStatus: evalAfter.LatestTransactionStatus,
                    TransactionStatuses: evalAfter.TransactionStatuses);
            }

            if (confirmedStatus == "TERMINATION_REQUESTED")
            {
                return new(orderId, confirmedStatus, confirmedCfOrderId, confirmedSessionId,
                    CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                    HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: true,
                    SuccessfulPaymentId: null, ConflictReason: "Order termination requested and still pending confirmation at Cashfree. Do not create another order until terminated.",
                    GatewayTransactionStatus: evalAfter.LatestTransactionStatus,
                    TransactionStatuses: evalAfter.TransactionStatuses);
            }

            if (confirmedStatus is "TERMINATED" or "EXPIRED" or "CANCELLED")
            {
                return new(orderId, confirmedStatus, confirmedCfOrderId, confirmedSessionId,
                    CanReuseActive: false, CanReplaceTerminalUnpaid: true,
                    HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                    SuccessfulPaymentId: null, ConflictReason: null,
                    GatewayTransactionStatus: evalAfter.LatestTransactionStatus,
                    TransactionStatuses: evalAfter.TransactionStatuses);
            }

            return new(orderId, confirmedStatus, confirmedCfOrderId, confirmedSessionId,
                CanReuseActive: false, CanReplaceTerminalUnpaid: false,
                HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
                SuccessfulPaymentId: null, ConflictReason: $"Order status '{confirmedStatus}' after termination requires manual reconciliation.",
                GatewayTransactionStatus: evalAfter.LatestTransactionStatus,
                TransactionStatuses: evalAfter.TransactionStatuses);
        }

        return new(orderId, orderStatus, cfOrderId, sessionId,
            CanReuseActive: false, CanReplaceTerminalUnpaid: false,
            HasSuccessfulPayment: false, HasPendingOrUncertainPayment: false, IsTerminationPending: false,
            SuccessfulPaymentId: null, ConflictReason: $"Order status '{orderStatus}' is not payable and requires manual reconciliation.",
            GatewayTransactionStatus: evalBefore.LatestTransactionStatus,
            TransactionStatuses: evalBefore.TransactionStatuses);
    }

    public async Task<OrderInspectionResult> TerminateOrderAsync(
        string mode,
        string orderId,
        decimal expectedAmount,
        int credentialId,
        Guid idempotencyKey,
        CancellationToken ct = default)
    {
        MutationKey(idempotencyKey);
        return await InspectOrderForResumeOrRestartAsync(
            mode, orderId, expectedAmount, credentialId, restartRequested: true, terminationIdempotencyKey: idempotencyKey, ct);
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
            orderId, amount, customerId, customerPhone, _configuration,
            PaymentModePolicy.CashfreeWebhookFlow.CmsSubscription, mode);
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
            !PaymentModePolicy.IsValidMode(mode) || credentialId <= 0 ||
            !CashfreeWebhookRequestReader.TryValidateWebhookTimestamp(timestamp) ||
            !CashfreeWebhookRequestReader.TryDecodeCanonicalSignature(signature, out var received))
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
