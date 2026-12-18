using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using AuthDemo.Controllers;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthDemo.Tests;

public sealed class CmsSubscriptionWebhookLifecycleTests
{
    private const string CmsSecret = "cfsk_cms_lifecycle_secret_123456";

    private static Func<HttpRequestMessage, HttpResponseMessage> MockCashfreeCmsResponder(
        string orderId,
        string cfOrderId,
        string paymentId,
        decimal amount,
        string orderStatus = "PAID",
        string paymentStatus = "SUCCESS")
    {
        return req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (path.EndsWith($"/orders/{orderId}/payments/{paymentId}", StringComparison.OrdinalIgnoreCase))
            {
                return StubHttpMessageHandler.Json(new
                {
                    cf_payment_id = paymentId,
                    order_id = orderId,
                    payment_amount = amount,
                    payment_currency = "INR",
                    payment_status = paymentStatus
                });
            }
            if (path.EndsWith($"/orders/{orderId}/payments", StringComparison.OrdinalIgnoreCase))
            {
                return StubHttpMessageHandler.Json(new[]
                {
                    new
                    {
                        cf_payment_id = paymentId,
                        order_id = orderId,
                        payment_amount = amount,
                        payment_currency = "INR",
                        payment_status = paymentStatus
                    }
                });
            }
            if (path.EndsWith($"/orders/{orderId}", StringComparison.OrdinalIgnoreCase))
            {
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = cfOrderId,
                    order_id = orderId,
                    order_amount = amount,
                    order_currency = "INR",
                    order_status = orderStatus
                });
            }
            return StubHttpMessageHandler.Json(new { message = $"Unexpected route {path}" }, System.Net.HttpStatusCode.NotFound);
        };
    }

    private static (Hospital Hosp, User Admin, SubscriptionPlan Plan, CashfreeMerchantCredential CmsCred, SubscriptionPurchase Purchase) SeedCmsPurchase(
        TestCmsFixture fixture,
        AppDbContext db,
        string secretKey,
        string purchaseType,
        string orderId,
        decimal amount,
        bool withCreatedAdmin = true,
        bool includesLab = false,
        bool includesPharmacy = false)
    {
        var hosp = new Hospital { Name = "Clinic Sub Test", IsActive = true };
        db.Hospitals.Add(hosp);
        db.SaveChanges();

        var (cmsCred, _) = fixture.SeedSharedCredentials(db, hospitalId: hosp.Id, secretKey: secretKey);

        var admin = new User
        {
            Name = "Owner",
            Email = $"owner-{Guid.NewGuid():N}@pulseleef.com",
            MobileNumber = "9876543210",
            Role = "Admin",
            HospitalId = hosp.Id,
            IsActive = true,
            EmailVerified = true,
            MustChangePassword = false
        };
        db.Users.Add(admin);

        var plan = new SubscriptionPlan
        {
            Name = $"Plan {purchaseType}",
            PlanType = purchaseType == "Upgrade" ? "Premium" : "Super",
            DurationMonths = 1,
            IncludesCms = true,
            IncludesLab = includesLab,
            IncludesPharmacy = includesPharmacy,
            Price = amount,
            MaxBranches = 3,
            DailyAppointmentLimit = 100
        };
        db.SubscriptionPlans.Add(plan);
        db.SaveChanges();

        var purchase = new SubscriptionPurchase
        {
            Name = admin.Name!,
            Email = admin.Email!,
            MobileNumber = admin.MobileNumber!,
            SubscriptionPlanId = plan.Id,
            Amount = amount,
            FinalPayableAmount = amount,
            PurchaseType = purchaseType,
            PurchasedDurationMonths = 1,
            PurchasedIncludesCms = true,
            PurchasedIncludesLab = includesLab,
            PurchasedIncludesPharmacy = includesPharmacy,
            PurchasedMaxBranches = 3,
            PurchasedDailyAppointmentLimit = 100,
            PaymentStatus = "Pending",
            GatewayOrderId = orderId,
            GatewayMode = "Live",
            CashfreeCredentialId = cmsCred.Id,
            PaymentIdempotencyKey = Guid.NewGuid(),
            AdminCreationStatus = withCreatedAdmin ? "Created" : "Pending",
            AdminUserId = admin.Id,
            HospitalId = hosp.Id
        };
        db.SubscriptionPurchases.Add(purchase);
        db.SaveChanges();
        return (hosp, admin, plan, cmsCred, purchase);
    }

    [Theory]
    [InlineData("Initial", true)]
    [InlineData("Renewal", false)]
    [InlineData("Upgrade", false)]
    public async Task SuccessfulSubscriptionWebhook_ProcessesInitialRenewalAndUpgradeWithoutTouchingHospitalLedgers(
        string purchaseType,
        bool expectAutoActivation)
    {
        var orderId = $"cms-{purchaseType.ToLowerInvariant()}-100";
        var cfOrderId = $"cf_ord_{purchaseType}_100";
        var cfPayId = $"cf_pay_{purchaseType}_100";
        const decimal amount = 1499m;

        using var fixture = new TestCmsFixture("Live", httpResponder: MockCashfreeCmsResponder(orderId, cfOrderId, cfPayId, amount));
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, _, _, _, purchase) = SeedCmsPurchase(
            fixture, db, CmsSecret, purchaseType, orderId, amount,
            includesLab: true, includesPharmacy: true);

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var raw = JsonSerializer.Serialize(new
        {
            event_type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = orderId, order_amount = amount, order_currency = "INR" },
                payment = new { cf_payment_id = cfPayId, payment_status = "SUCCESS", payment_amount = amount, payment_currency = "INR" }
            }
        });
        var sig = TestCmsFixture.SignWebhook(CmsSecret, raw, ts);

        var ctrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        ctrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(raw, sig, ts.ToString());
        var res = await ctrl.Receive("Live");

        Assert.True(TestCmsFixture.StatusCodeOf(res) == 200, $"Expected 200, got {TestCmsFixture.StatusCodeOf(res)}: {TestCmsFixture.JsonBodyOf(res)}\nLOGS:\n{fixture.DumpLogs()}");

        var updated = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal("Paid", updated.PaymentStatus);
        Assert.True(updated.IsGatewayPaymentVerified);
        Assert.Equal(cfPayId, updated.GatewayPaymentId);
        Assert.True(updated.PurchasedIncludesLab);
        Assert.True(updated.PurchasedIncludesPharmacy);
        Assert.Equal(expectAutoActivation, updated.ActivatedAt.HasValue);

        if (expectAutoActivation)
        {
            Assert.True(await db.ClinicSubscriptions.AsNoTracking().AnyAsync(s => s.HospitalId == hosp.Id && s.Status == "Active"));
            Assert.True((await db.Hospitals.AsNoTracking().SingleAsync(h => h.Id == hosp.Id)).IsActive);
        }
        else
        {
            Assert.Equal("AwaitingActivation", updated.PurchaseLifecycleStatus);
        }

        // Duplicate webhook delivery must remain idempotent without creating second ClinicSubscription.
        ctrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(raw, sig, ts.ToString());
        var dupRes = await ctrl.Receive("Live");
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(dupRes));
        Assert.True(TestCmsFixture.JsonBodyOf(dupRes).GetProperty("duplicate").GetBoolean());
        Assert.Equal(expectAutoActivation ? 1 : 0, await db.ClinicSubscriptions.AsNoTracking().CountAsync(s => s.HospitalId == hosp.Id));
        Assert.Equal(0, await db.BillingPaymentTransactions.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task FailedPaymentAndAmountMismatch_PreserveSecurityAndDoNotMarkPaid()
    {
        const string orderId = "cms-fail-amt-200";
        using var fixture = new TestCmsFixture("Live", httpResponder: MockCashfreeCmsResponder(orderId, "cf_o_200", "cf_p_200", 1499m));
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, _, _, _, purchase) = SeedCmsPurchase(fixture, db, CmsSecret, "Renewal", orderId, 1499m);

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // 1. Amount mismatch on PAYMENT_SUCCESS_WEBHOOK -> must not mark Paid.
        var mismatchRaw = JsonSerializer.Serialize(new
        {
            type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = orderId, order_amount = 1.00m, order_currency = "INR" },
                payment = new { cf_payment_id = "cf_p_200", payment_status = "SUCCESS", payment_amount = 1.00m, payment_currency = "INR" }
            }
        });
        var mismatchSig = TestCmsFixture.SignWebhook(CmsSecret, mismatchRaw, ts);
        var ctrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        ctrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(mismatchRaw, mismatchSig, ts.ToString());
        var mismatchRes = await ctrl.Receive("Live");
        Assert.NotEqual("Paid", (await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id)).PaymentStatus);
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(mismatchRes));
        Assert.False((await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id)).IsGatewayPaymentVerified);

        // 2. PAYMENT_FAILED_WEBHOOK marks purchase Failed with sanitized reason.
        var failRaw = JsonSerializer.Serialize(new
        {
            event_type = "PAYMENT_FAILED_WEBHOOK",
            data = new
            {
                order = new { order_id = orderId, order_amount = 1499m, order_currency = "INR" },
                payment = new { cf_payment_id = "cf_p_fail", payment_status = "FAILED", payment_message = "Insufficient balance" }
            }
        });
        var failSig = TestCmsFixture.SignWebhook(CmsSecret, failRaw, ts);
        ctrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(failRaw, failSig, ts.ToString());
        var failRes = await ctrl.Receive("Live");
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(failRes));

        var afterFail = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal("Failed", afterFail.PaymentStatus);
        Assert.Contains("Insufficient balance", afterFail.PaymentFailureReason);
        Assert.False(afterFail.IsGatewayPaymentVerified);
    }

    [Fact]
    public async Task ConcurrentWebhookDeliveries_ProduceSingleActivationAndZeroDuplicateRows()
    {
        const string orderId = "cms-concurrent-300";
        const string cfOrderId = "cf_ord_concurrent_300";
        const string cfPayId = "cf_pay_concurrent_300";
        const decimal amount = 1999m;

        using var fixture = new TestCmsFixture("Live", httpResponder: MockCashfreeCmsResponder(orderId, cfOrderId, cfPayId, amount));
        int purchaseId;
        int hospitalId;
        using (var seedScope = fixture.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var (hosp, _, _, _, purchase) = SeedCmsPurchase(fixture, db, CmsSecret, "Initial", orderId, amount);
            purchaseId = purchase.Id;
            hospitalId = hosp.Id;
        }

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var raw = JsonSerializer.Serialize(new
        {
            type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = orderId, order_amount = amount, order_currency = "INR" },
                payment = new { cf_payment_id = cfPayId, payment_status = "SUCCESS", payment_amount = amount, payment_currency = "INR" }
            }
        });
        var sig = TestCmsFixture.SignWebhook(CmsSecret, raw, ts);

        async Task<int> SendOnce()
        {
            using var s = fixture.CreateScope();
            var ctrl = TestCmsFixture.CreateCmsWebhookController(s.ServiceProvider);
            ctrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(raw, sig, ts.ToString());
            return TestCmsFixture.StatusCodeOf(await ctrl.Receive("Live"));
        }

        var statuses = await Task.WhenAll(SendOnce(), SendOnce());
        Assert.All(statuses, code => Assert.Equal(200, code));

        using var verifyScope = fixture.CreateScope();
        var vdb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var finalPurchase = await vdb.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchaseId);
        Assert.Equal("Paid", finalPurchase.PaymentStatus);
        Assert.True(finalPurchase.ActivatedAt.HasValue);
        Assert.Equal(1, await vdb.ClinicSubscriptions.AsNoTracking().CountAsync(x => x.HospitalId == hospitalId));
    }

    [Fact]
    public async Task ExpiredUnpaidOrder_RotatesGatewayOrderIdAndSessionWhenCreatingOrderAgain()
    {
        var oldOrderId = "cms-expired-order-old";
        var newSessionId = "session_fresh_456";
        var createdOrderIds = new List<string>();

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = "cf_old_expired_1",
                    order_id = oldOrderId,
                    order_amount = 799m,
                    order_currency = "INR",
                    order_status = "EXPIRED"
                });
            if (req.Method == HttpMethod.Post && path.EndsWith("/orders"))
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                var reqJson = JsonDocument.Parse(body).RootElement;
                var newOrderId = reqJson.GetProperty("order_id").GetString()!;
                createdOrderIds.Add(newOrderId);
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = "cf_new_active_456",
                    order_id = newOrderId,
                    order_amount = 799m,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    payment_session_id = newSessionId
                });
            }
            return StubHttpMessageHandler.Json(new { }, System.Net.HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, _, plan, _, purchase) = SeedCmsPurchase(fixture, db, CmsSecret, "Renewal", oldOrderId, 799m);
        var (hosp2, admin2) = (purchase.HospitalId!.Value, purchase.AdminUserId!.Value);
        db.ClinicSubscriptions.Add(new ClinicSubscription
        {
            HospitalId = hosp2,
            SubscriptionPlanId = plan.Id,
            StartDate = DateTime.UtcNow.AddDays(-25),
            EndDate = DateTime.UtcNow.AddDays(5),
            Amount = 799m,
            Status = "Active",
            IncludesCms = true,
            PurchasedMaxBranches = 3,
            PurchasedDailyAppointmentLimit = 100
        });
        purchase.CfOrderId = "cf_old_expired_1";
        purchase.PaymentSessionId = "stale_broken_session";
        db.SaveChanges();

        var user = TestCmsFixture.MakeUser(admin2, "Admin", hosp2, email: purchase.Email);
        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider, user);
        var res = await ctrl.CreateOrder(purchase.Id);

        Assert.True(TestCmsFixture.StatusCodeOf(res) == 200, $"Expected 200, got {TestCmsFixture.StatusCodeOf(res)}: {TestCmsFixture.JsonBodyOf(res)}\nLOGS:\n{fixture.DumpLogs()}");
        var json = TestCmsFixture.JsonBodyOf(res);
        Assert.Equal(newSessionId, json.GetProperty("paymentSessionId").GetString());
        Assert.Single(createdOrderIds);
        Assert.NotEqual(oldOrderId, createdOrderIds[0]);

        var updated = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal(createdOrderIds[0], updated.GatewayOrderId);
        Assert.Equal(newSessionId, updated.PaymentSessionId);
        Assert.Equal("Pending", updated.PaymentStatus);
    }

    [Fact]
    public async Task PendingSubscription_NetworkInterruption_RecoversPaymentWithoutDoubleCharging()
    {
        const string orderId = "cms-recover-test-500";
        const string cfOrderId = "cf_ord_recover_500";
        const string cfPayId = "cf_pay_recover_500";
        const decimal amount = 899m;

        using var fixture = new TestCmsFixture("Test", httpResponder: MockCashfreeCmsResponder(orderId, cfOrderId, cfPayId, amount));
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var (_, admin, plan, _, purchase) = SeedCmsPurchase(fixture, db, CmsSecret, "Renewal", orderId, amount);
        purchase.GatewayMode = "Test";
        purchase.CfOrderId = cfOrderId;
        db.ClinicSubscriptions.Add(new ClinicSubscription
        {
            HospitalId = purchase.HospitalId!.Value,
            SubscriptionPlanId = plan.Id,
            StartDate = DateTime.UtcNow.AddDays(-20),
            EndDate = DateTime.UtcNow.AddDays(10),
            Amount = amount,
            Status = "Active",
            IncludesCms = true,
            PurchasedMaxBranches = 3,
            PurchasedDailyAppointmentLimit = 100
        });
        db.SaveChanges();

        var user = TestCmsFixture.MakeUser(admin.Id, "Admin", purchase.HospitalId.Value, email: purchase.Email);
        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider, user);

        // Simulated network interruption: webhook didn't arrive yet, frontend calls Verify.
        var verifyRes = await ctrl.Verify(new VerifyCmsCashfreePaymentDto { PurchaseId = purchase.Id });
        Assert.True(TestCmsFixture.StatusCodeOf(verifyRes) == 200, $"Expected 200 on Verify recovery, got {TestCmsFixture.StatusCodeOf(verifyRes)}: {TestCmsFixture.JsonBodyOf(verifyRes)}\nLOGS:\n{fixture.DumpLogs()}");

        var verified = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal("Paid", verified.PaymentStatus);
        Assert.True(verified.IsGatewayPaymentVerified);
        Assert.Equal(cfPayId, verified.GatewayPaymentId);

        // Attempting CreateOrder after payment was recovered must reject with 409 Conflict (no duplicate Cashfree order).
        var secondOrderAttempt = await ctrl.CreateOrder(purchase.Id);
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(secondOrderAttempt));
        Assert.Contains("already paid", TestCmsFixture.JsonBodyOf(secondOrderAttempt).GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
    }
}
