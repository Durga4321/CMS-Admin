using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using AuthDemo.Data;
using Microsoft.Extensions.Configuration;

namespace AuthDemo.Services;

// Temporary compatibility shim. No Razorpay network requests or credential
// access are permitted. Remove once all callers and DI registrations migrate.
public sealed class CmsSubscriptionRazorpayService
{
    public CmsSubscriptionRazorpayService(
        IHttpClientFactory factory,
        IConfiguration configuration,
        AppDbContext db,
        RazorpayCredentialStore credentialStore)
    {
        // Keep the constructor contract for existing DI registrations only.
    }

    private static InvalidOperationException Disabled() => new(
        "Legacy CMS Razorpay integration is disabled. Use the Cashfree workflow. " +
        "Historical Razorpay operations require separate manual review.");

    public string GetPublicKeyId(string mode, int? credentialId = null) => throw Disabled();

    public Task<(string OrderId, string KeyId, int? CredentialId)>
        CreateOrderWithCredentialAsync(
            decimal amount,
            string receipt,
            string mode) => throw Disabled();

    public Task<(string OrderId, string KeyId)> CreateOrderAsync(
        decimal amount, string receipt, string mode) => throw Disabled();

    public bool VerifySignature(
        string orderId,
        string paymentId,
        string signature,
        string mode,
        int? credentialId = null) => throw Disabled();

    public Task<bool> IsCapturedPaymentAsync(
        string paymentId,
        string expectedOrderId,
        decimal expectedAmount,
        string mode,
        int? credentialId = null) => throw Disabled();

    public Task<List<RazorpaySettlementSummary>> FetchSettlementsAsync(string mode, DateTime fromUtc, DateTime toUtc, int? credentialId = null) => throw Disabled();

    public Task<string> UploadDisputeDocumentAsync(string mode, Stream stream, string fileName, string contentType, int? credentialId = null) => throw Disabled();

    public Task<(string Status, string PayloadJson)> ContestDisputeAsync(string mode, string disputeId, decimal amount, string summary, string evidenceType, IReadOnlyList<string> documentIds, int? credentialId = null) => throw Disabled();

    public Task<(string Status, string PayloadJson)> AcceptDisputeAsync(string mode, string disputeId, int? credentialId = null) => throw Disabled();

    public Task<(string RefundId, string Status)> RefundAsync(
        string paymentId, decimal amount, string mode, string? reason, int? credentialId = null) => throw Disabled();

    public Task<(string RefundId, string PaymentId, long AmountPaise,
        string? Currency, string Status)> FetchRefundAsync(
        string refundId, string mode, int? credentialId = null) => throw Disabled();

    public Task<List<(string RefundId, string PaymentId, long AmountPaise,
        string? Currency, string Status)>> FetchPaymentRefundsAsync(
        string paymentId, string mode, int? credentialId = null) => throw Disabled();

}
