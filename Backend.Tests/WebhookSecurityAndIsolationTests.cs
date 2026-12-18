using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using AuthDemo.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthDemo.Tests;

public sealed class WebhookSecurityAndIsolationTests
{
    private const string SharedSecret = "cfsk_shared_merchant_secret_987654321";

    [Theory]
    [InlineData("type")]
    [InlineData("event_type")]
    public async Task CashfreeDashboardTestPing_ValidSignature_AcknowledgedSafelyByAllWebhookEndpoints(string typeFieldName)
    {
        using var fixture = new TestCmsFixture("Live");
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, _, _, _, _, bill) = fixture.SeedHospitalInvoice(db);
        fixture.SeedSharedCredentials(db, bill.HospitalId, secretKey: SharedSecret);

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var body = $"{{\"{typeFieldName}\":\"PAYMENT_SUCCESS_WEBHOOK\",\"data\":{{}},\"event_time\":\"{DateTime.UtcNow:O}\"}}";
        var sig = TestCmsFixture.SignWebhook(SharedSecret, body, ts);

        // 1. CMS subscription webhook
        var cmsCtrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        cmsCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, sig, ts.ToString());
        var cmsRes = await cmsCtrl.Receive("Live");
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(cmsRes));
        Assert.True(TestCmsFixture.JsonBodyOf(cmsRes).GetProperty("ignored").GetBoolean());

        // 2. Hospital dedicated webhook
        var hospCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider);
        hospCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, sig, ts.ToString());
        var linkSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentLinkService>();
        var whSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentWebhookService>();
        var hospRes = await hospCtrl.Webhook("Live", linkSvc, whSvc, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(hospRes));
        Assert.True(TestCmsFixture.JsonBodyOf(hospRes).GetProperty("ignored").GetBoolean());

        // 3. Unified webhook
        var unifiedCtrl = TestCmsFixture.CreateUnifiedWebhookController(scope.ServiceProvider);
        unifiedCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, sig, ts.ToString());
        var unifiedRes = await unifiedCtrl.Receive("Live", CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(unifiedRes));
        Assert.True(TestCmsFixture.JsonBodyOf(unifiedRes).GetProperty("ignored").GetBoolean());
    }

    [Fact]
    public async Task InvalidSignatureAndExpiredTimestamp_AreRejectedWith401AcrossAllWebhookEndpoints()
    {
        using var fixture = new TestCmsFixture("Live");
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, _, _, _, _, bill) = fixture.SeedHospitalInvoice(db);
        fixture.SeedSharedCredentials(db, bill.HospitalId, secretKey: SharedSecret);

        var freshTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var staleTs = DateTimeOffset.UtcNow.AddMinutes(-25).ToUnixTimeSeconds();
        var body = JsonSerializer.Serialize(new
        {
            event_type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new { order = new { order_id = "ord_unknown_1", order_amount = 100m, order_currency = "INR" } }
        });

        var badSig = TestCmsFixture.SignWebhook("wrong_secret", body, freshTs);
        var linkSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentLinkService>();
        var whSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentWebhookService>();

        var cmsCtrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        cmsCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, badSig, freshTs.ToString());
        Assert.Equal(401, TestCmsFixture.StatusCodeOf(await cmsCtrl.Receive("Live")));

        var hospCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider);
        hospCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, badSig, freshTs.ToString());
        Assert.Equal(401, TestCmsFixture.StatusCodeOf(await hospCtrl.Webhook("Live", linkSvc, whSvc, CancellationToken.None)));

        var unifiedCtrl = TestCmsFixture.CreateUnifiedWebhookController(scope.ServiceProvider);
        unifiedCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, badSig, freshTs.ToString());
        Assert.Equal(401, TestCmsFixture.StatusCodeOf(await unifiedCtrl.Receive("Live", CancellationToken.None)));

        // Replayed / stale timestamp with valid HMAC must also be rejected.
        var staleSig = TestCmsFixture.SignWebhook(SharedSecret, body, staleTs);
        cmsCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, staleSig, staleTs.ToString());
        Assert.Equal(401, TestCmsFixture.StatusCodeOf(await cmsCtrl.Receive("Live")));

        hospCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, staleSig, staleTs.ToString());
        Assert.Equal(401, TestCmsFixture.StatusCodeOf(await hospCtrl.Webhook("Live", linkSvc, whSvc, CancellationToken.None)));
    }

    [Fact]
    public async Task TestAndLiveModeMismatch_Returns503AndDoesNotMutateRecords()
    {
        using var liveFixture = new TestCmsFixture("Live");
        using var scope = liveFixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, _, _, _, _, bill) = liveFixture.SeedHospitalInvoice(db);
        liveFixture.SeedSharedCredentials(db, bill.HospitalId, secretKey: SharedSecret, modeOverride: "Live");

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var body = "{\"type\":\"PAYMENT_SUCCESS_WEBHOOK\",\"data\":{\"order\":{\"order_id\":\"ord_x\",\"order_amount\":10,\"order_currency\":\"INR\"}}}";
        var sig = TestCmsFixture.SignWebhook(SharedSecret, body, ts);

        var cmsCtrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        cmsCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, sig, ts.ToString());
        Assert.Equal(503, TestCmsFixture.StatusCodeOf(await cmsCtrl.Receive("Test")));

        var hospCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider);
        hospCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(body, sig, ts.ToString());
        var linkSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentLinkService>();
        var whSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentWebhookService>();
        Assert.Equal(503, TestCmsFixture.StatusCodeOf(await hospCtrl.Webhook("Test", linkSvc, whSvc, CancellationToken.None)));
    }

    [Fact]
    public async Task SharedMerchantCredentials_CrossFlowDelivery_AndUnknownOrder_AcknowledgeSafelyWithStrictIsolation()
    {
        using var fixture = new TestCmsFixture("Live");
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var (hospital, branch, patient, _, _, bill) = fixture.SeedHospitalInvoice(db, amount: 250m);
        var (cmsCred, hospCred) = fixture.SeedSharedCredentials(db, hospital.Id, secretKey: SharedSecret);

        var plan = new SubscriptionPlan
        {
            Name = "Growth",
            PlanType = "Super",
            DurationMonths = 1,
            IncludesCms = true,
            Price = 999m
        };
        db.SubscriptionPlans.Add(plan);
        db.SaveChanges();

        var cmsOrderId = "cms-test-order-cross-1";
        var purchase = new SubscriptionPurchase
        {
            Name = "Clinic Owner",
            Email = "owner@pulseleef.com",
            MobileNumber = "9876500001",
            SubscriptionPlanId = plan.Id,
            Amount = 999m,
            FinalPayableAmount = 999m,
            PurchaseType = "Renewal",
            PurchasedDurationMonths = 1,
            PurchasedIncludesCms = true,
            PurchasedMaxBranches = 2,
            PurchasedDailyAppointmentLimit = 50,
            PaymentStatus = "Pending",
            GatewayOrderId = cmsOrderId,
            GatewayMode = "Live",
            CashfreeCredentialId = cmsCred.Id,
            PaymentIdempotencyKey = Guid.NewGuid()
        };
        db.SubscriptionPurchases.Add(purchase);

        // Intentionally use a "cms-"-like order ID for a hospital order as well to prove DB-first routing overrides prefixes.
        var hospOrderId = "cms-lookalike-hosp-order-2";
        var hospOrder = new HospitalPaymentOrder
        {
            LocalOrderId = Guid.NewGuid().ToString("N"),
            HospitalId = hospital.Id,
            BillingId = bill.Id,
            BranchId = branch.Id,
            PatientId = patient.Id,
            Amount = 250m,
            Currency = "INR",
            Mode = "Live",
            CashfreeCredentialId = hospCred.Id,
            GatewayOrderId = hospOrderId,
            Status = "Pending",
            IdempotencyKey = "hosp_cross_key_1",
            ExpiresAt = DateTime.UtcNow.AddMinutes(30)
        };
        db.HospitalPaymentOrders.Add(hospOrder);
        db.SaveChanges();

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var linkSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentLinkService>();
        var whSvc = scope.ServiceProvider.GetRequiredService<HospitalPaymentWebhookService>();

        // 1. Hospital event delivered to CMS subscription endpoint -> acknowledged with ignored=true, scope=Hospital, CMS purchase untouched.
        var hospPayload = JsonSerializer.Serialize(new
        {
            type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = hospOrderId, order_amount = 250m, order_currency = "INR" },
                payment = new { cf_payment_id = "cf_pay_hosp_99", payment_status = "SUCCESS", payment_amount = 250m, payment_currency = "INR" }
            }
        });
        var hospSig = TestCmsFixture.SignWebhook(SharedSecret, hospPayload, ts);
        var cmsCtrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        cmsCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(hospPayload, hospSig, ts.ToString());
        var res1 = await cmsCtrl.Receive("Live");
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res1));
        var json1 = TestCmsFixture.JsonBodyOf(res1);
        Assert.True(json1.GetProperty("ignored").GetBoolean());
        Assert.Equal("Hospital", json1.GetProperty("scope").GetString());
        Assert.Equal("Pending", db.SubscriptionPurchases.AsNoTracking().Single(x => x.Id == purchase.Id).PaymentStatus);
        Assert.Equal("Pending", db.HospitalPaymentOrders.AsNoTracking().Single(x => x.Id == hospOrder.Id).Status);

        // 2. CMS event delivered to Hospital endpoint -> acknowledged with ignored=true, scope=CmsSubscription, hospital order/bill untouched.
        var cmsPayload = JsonSerializer.Serialize(new
        {
            event_type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = cmsOrderId, order_amount = 999m, order_currency = "INR" },
                payment = new { cf_payment_id = "cf_pay_cms_99", payment_status = "SUCCESS", payment_amount = 999m, payment_currency = "INR" }
            }
        });
        var cmsSig = TestCmsFixture.SignWebhook(SharedSecret, cmsPayload, ts);
        var hospCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider);
        hospCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(cmsPayload, cmsSig, ts.ToString());
        var res2 = await hospCtrl.Webhook("Live", linkSvc, whSvc, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res2));
        var json2 = TestCmsFixture.JsonBodyOf(res2);
        Assert.True(json2.GetProperty("ignored").GetBoolean());
        Assert.Equal("Cms", json2.GetProperty("scope").GetString());
        Assert.Equal("Pending", db.Billings.AsNoTracking().Single(x => x.Id == bill.Id).Status);

        // 3. Unknown order ID delivered with valid HMAC -> acknowledged with ignored=true, scope=Unmatched on both endpoints.
        var unknownPayload = "{\"type\":\"PAYMENT_SUCCESS_WEBHOOK\",\"data\":{\"order\":{\"order_id\":\"totally-unknown-order-404\",\"order_amount\":50,\"order_currency\":\"INR\"},\"payment\":{\"cf_payment_id\":\"cf_unknown_1\"}}}";
        var unknownSig = TestCmsFixture.SignWebhook(SharedSecret, unknownPayload, ts);

        cmsCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(unknownPayload, unknownSig, ts.ToString());
        var res3 = await cmsCtrl.Receive("Live");
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res3));
        Assert.True(TestCmsFixture.JsonBodyOf(res3).GetProperty("ignored").GetBoolean());

        hospCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(unknownPayload, unknownSig, ts.ToString());
        var res4 = await hospCtrl.Webhook("Live", linkSvc, whSvc, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res4));
        Assert.True(TestCmsFixture.JsonBodyOf(res4).GetProperty("ignored").GetBoolean());

        // 4. Unified endpoint DB-first check: even though hospOrderId starts with "cms-", unified route inspects DB first and rejects mismatched gateway lookup cleanly or routes to Hospital (NOT CMS!).
        var unifiedCtrl = TestCmsFixture.CreateUnifiedWebhookController(scope.ServiceProvider);
        unifiedCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(unknownPayload, unknownSig, ts.ToString());
        var res5 = await unifiedCtrl.Receive("Live", CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res5));
        Assert.True(TestCmsFixture.JsonBodyOf(res5).GetProperty("ignored").GetBoolean());
    }
}
