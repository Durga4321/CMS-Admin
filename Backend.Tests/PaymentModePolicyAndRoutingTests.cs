using System.IO;
using System.Text.Json;
using AuthDemo.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuthDemo.Tests;

public sealed class PaymentModePolicyAndRoutingTests
{
    [Fact]
    public void ProductionConfiguration_SpecifiesFlowSpecificWebhookAndReturnTemplates()
    {
        var prodJsonPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "Backend", "appsettings.Production.json"));
        Assert.True(File.Exists(prodJsonPath), $"Missing appsettings.Production.json at {prodJsonPath}");

        var config = new ConfigurationBuilder()
            .AddJsonFile(prodJsonPath, optional: false)
            .Build();

        Assert.Equal(
            "https://pulseleef.com/api/cms/subscription-payments/webhook/Live",
            PaymentModePolicy.GetConfiguredCashfreeWebhookUrl(config, PaymentModePolicy.CashfreeWebhookFlow.CmsSubscription, "Live"));
        Assert.Equal(
            "https://pulseleef.com/api/cms/subscription-payments/webhook/Test",
            PaymentModePolicy.GetConfiguredCashfreeWebhookUrl(config, PaymentModePolicy.CashfreeWebhookFlow.CmsSubscription, "Test"));

        Assert.Equal(
            "https://pulseleef.com/api/hospital-payments/webhooks/cashfree/Live",
            PaymentModePolicy.GetConfiguredCashfreeWebhookUrl(config, PaymentModePolicy.CashfreeWebhookFlow.HospitalPayment, "Live"));
        Assert.Equal(
            "https://pulseleef.com/api/hospital-payments/webhooks/cashfree/Test",
            PaymentModePolicy.GetConfiguredCashfreeWebhookUrl(config, PaymentModePolicy.CashfreeWebhookFlow.HospitalPayment, "Test"));

        Assert.Equal(
            "https://pulseleef.com/api/payments/cashfree/webhook",
            PaymentModePolicy.GetConfiguredCashfreeWebhookUrl(config, PaymentModePolicy.CashfreeWebhookFlow.Unified, "Live"));

        Assert.Equal(
            "https://pulseleef.com/subscription?order_id=cms-order-99",
            PaymentModePolicy.GetConfiguredCashfreeReturnUrl(config, PaymentModePolicy.CashfreeWebhookFlow.CmsSubscription, "cms-order-99"));
    }

    [Theory]
    [InlineData(PaymentModePolicy.CashfreeWebhookFlow.CmsSubscription, "Live", "https://pulseleef.com/api/cms/subscription-payments/webhook/Live")]
    [InlineData(PaymentModePolicy.CashfreeWebhookFlow.CmsSubscription, "Test", "https://pulseleef.com/api/cms/subscription-payments/webhook/Test")]
    [InlineData(PaymentModePolicy.CashfreeWebhookFlow.HospitalPayment, "Live", "https://pulseleef.com/api/hospital-payments/webhooks/cashfree/Live")]
    [InlineData(PaymentModePolicy.CashfreeWebhookFlow.HospitalPayment, "Test", "https://pulseleef.com/api/hospital-payments/webhooks/cashfree/Test")]
    public void BuildCashfreeOrderPayload_SetsFlowSpecificNotifyUrl(
        PaymentModePolicy.CashfreeWebhookFlow flow,
        string mode,
        string expectedNotifyUrl)
    {
        var prodJsonPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "Backend", "appsettings.Production.json"));
        var config = new ConfigurationBuilder().AddJsonFile(prodJsonPath).Build();

        var payloadObj = PaymentModePolicy.BuildCashfreeOrderPayload(
            "ord_test_123",
            499.00m,
            "cust_1",
            "9876543210",
            config,
            flow,
            mode);

        var json = JsonDocument.Parse(JsonSerializer.Serialize(payloadObj)).RootElement;
        var notifyUrl = json.GetProperty("order_meta").GetProperty("notify_url").GetString();
        Assert.Equal(expectedNotifyUrl, notifyUrl);
    }
}
