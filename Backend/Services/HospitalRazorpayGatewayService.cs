using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using Microsoft.Extensions.Configuration;

namespace AuthDemo.Services;

// Disabled legacy compatibility shim. Never use for new payments.
// Keep signatures and evidence type until all callers are migrated.
public sealed class HospitalRazorpayGatewayService
{
    private static InvalidOperationException Disabled() => new(
        "Legacy Razorpay gateway is disabled. Use the Cashfree flow for new payments; historical gateway operations require manual review.");

    public HospitalRazorpayGatewayService(
        IHttpClientFactory factory,
        IConfiguration configuration,
        AppDbContext db,
        RazorpayCredentialStore credentialStore)
    {
        // Preserve dependency injection constructor compatibility.
    }

    public string PublicKey(int hospitalId, string mode) => throw Disabled();

    public string PublicKey(int hospitalId, string mode, int? credentialId) => throw Disabled();

    public Task<(string GatewayOrderId, int? RazorpayCredentialId)> CreateOrderWithCredentialAsync(
        int hospitalId, string mode, decimal amount, string receipt) => throw Disabled();

    public Task<(string QrId, string ImageUrl, string Status, int? CredentialId)>
        CreateFixedAmountQrAsync(
            int hospitalId,
            string mode,
            decimal amount,
            string localPaymentReference,
            DateTime expiresAtUtc,
            int? credentialId = null) => throw Disabled();

    public Task<string> CreateOrderAsync(int hospitalId, string mode, decimal amount, string receipt) => throw Disabled();

    public bool VerifyCheckoutSignature(int hospitalId, string mode, string orderId, string paymentId, string signature, int? credentialId = null) => false;

    public bool VerifyWebhookSignature(int hospitalId, string mode, string rawBody, string signature, int? credentialId = null) => false;

    public Task<bool> VerifyCapturedQrPaymentAsync(
        int hospitalId, string mode, string gatewayQrId, string gatewayPaymentId,
        decimal expectedAmount, int? credentialId = null) => throw Disabled();

    public Task<(bool Captured, string OrderId, long AmountPaise, string Currency, string Status)> FetchPaymentAsync(
        int hospitalId, string mode, string paymentId, int? credentialId = null) => throw Disabled();

    public Task<bool> VerifyCapturedOrderPaymentAsync(
        int hospitalId,
        string mode,
        string gatewayOrderId,
        string gatewayPaymentId,
        decimal expectedAmount,
        int? credentialId = null) => throw Disabled();

    public Task<List<RazorpaySettlementSummary>> FetchSettlementsAsync(int hospitalId, string mode, DateTime fromUtc, DateTime toUtc, int? credentialId = null) => throw Disabled();

    public Task<string> UploadDisputeDocumentAsync(int hospitalId, string mode, Stream stream, string fileName, string contentType, int? credentialId = null) => throw Disabled();

    public Task<(string Status, string PayloadJson)> ContestDisputeAsync(int hospitalId, string mode, string disputeId, decimal amount, string summary, string evidenceType, IReadOnlyList<string> documentIds, int? credentialId = null) => throw Disabled();

    public Task<(string Status, string PayloadJson)> AcceptDisputeAsync(int hospitalId, string mode, string disputeId, int? credentialId = null) => throw Disabled();

    public Task<(string RefundId, string PaymentId, long AmountPaise, string Currency, string Status)> FetchRefundAsync(
        int hospitalId, string mode, string refundId, int? credentialId = null) => throw Disabled();

    public Task<List<(string RefundId, string PaymentId, long AmountPaise, string Currency, string Status)>> FetchPaymentRefundsAsync(
        int hospitalId, string mode, string paymentId, int? credentialId = null) => throw Disabled();

    public Task<(string RefundId, string Status)> RefundAsync(int hospitalId, string mode, string paymentId, decimal amount, string? reason, int? credentialId = null) => throw Disabled();

    public sealed record HospitalSettlementTransactionEvidence(
        string SettlementId, string EntityId, string EntityType,
        long AmountPaise, long FeePaise, long TaxPaise,
        string? GatewayTransactionId, string? Currency, DateTime? CreatedAtUtc,
        long DebitPaise, long CreditPaise);

    public Task<List<HospitalSettlementTransactionEvidence>> FetchSettlementTransactionsAsync(
        int hospitalId, string mode, string settlementId, DateTime settledAtUtc,
        int? credentialId = null, CancellationToken cancellationToken = default) => throw Disabled();

}
