using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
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

public sealed class CmsSubscriptionPaymentRecoveryTests
{
    private const string CmsSecret1 = "cfsk_cms_recovery_secret_v1_111";
    private const string CmsSecret2 = "cfsk_cms_recovery_secret_v2_222";

    private static (Hospital Hosp, User Admin, SubscriptionPlan Plan, CashfreeMerchantCredential Cred, SubscriptionPurchase Purchase)
        SeedPendingPurchase(
            TestCmsFixture fixture,
            AppDbContext db,
            string? existingOrderId = "cms-existing-order-1",
            decimal amount = 7999m,
            string purchaseType = "Initial",
            bool activeSubscriptionExists = false)
    {
        var hosp = new Hospital { Name = "Recovery Clinic", IsActive = true };
        db.Hospitals.Add(hosp);
        db.SaveChanges();

        var (cred, _) = fixture.SeedSharedCredentials(db, hosp.Id, secretKey: CmsSecret1);
        var admin = new User
        {
            Name = "Clinic Admin",
            Email = $"admin-{Guid.NewGuid():N}@pulseleef.com",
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
            Name = "Pro Annual",
            PlanType = "Standard",
            Price = amount,
            DurationMonths = 12,
            IncludesCms = true,
            MaxBranches = 3,
            DailyAppointmentLimit = 100,
            IsActive = true
        };
        db.SubscriptionPlans.Add(plan);
        db.SaveChanges();

        if (activeSubscriptionExists)
        {
            db.ClinicSubscriptions.Add(new ClinicSubscription
            {
                HospitalId = hosp.Id,
                SubscriptionPlanId = plan.Id,
                StartDate = DateTime.UtcNow.AddDays(-20),
                EndDate = DateTime.UtcNow.AddDays(345),
                Amount = amount,
                Status = "Active",
                IncludesCms = true,
                PurchasedMaxBranches = 3,
                PurchasedDailyAppointmentLimit = 100,
                CreatedByUserId = admin.Id
            });
            db.SaveChanges();
        }

        var purchase = new SubscriptionPurchase
        {
            Name = admin.Name,
            Email = admin.Email!,
            MobileNumber = admin.MobileNumber,
            SubscriptionPlanId = plan.Id,
            Amount = amount,
            PurchaseType = purchaseType,
            PurchasedDurationMonths = 12,
            PurchasedIncludesCms = true,
            PurchasedMaxBranches = 3,
            PurchasedDailyAppointmentLimit = 100,
            PaymentMethod = "Cashfree",
            PaymentStatus = "Pending",
            GatewayMode = existingOrderId != null ? "Live" : null,
            GatewayOrderId = existingOrderId,
            CashfreeCredentialId = existingOrderId != null ? cred.Id : null,
            CfOrderId = existingOrderId != null ? $"cf_{existingOrderId}" : null,
            PaymentSessionId = existingOrderId != null ? $"session_{existingOrderId}" : null,
            PaymentIdempotencyKey = existingOrderId != null ? Guid.NewGuid() : null,
            PaymentAttemptCount = existingOrderId != null ? 1 : 0,
            LastPaymentAttemptAt = existingOrderId != null ? DateTime.UtcNow.AddMinutes(-10) : null,
            AdminCreationStatus = "Created",
            AdminUserId = admin.Id,
            HospitalId = hosp.Id,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10)
        };
        db.SubscriptionPurchases.Add(purchase);
        db.SaveChanges();

        return (hosp, admin, plan, cred, purchase);
    }

    [Fact]
    public async Task NewAdminSubscriptionPayment_CreatesInitialOrderAndAttemptHistory_WithReusedExistingOrderFalse()
    {
        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            var ordId = JsonDocument.Parse(body).RootElement.GetProperty("order_id").GetString()!;
            return StubHttpMessageHandler.Json(new
            {
                cf_order_id = $"cf_{ordId}",
                order_id = ordId,
                order_amount = 4m,
                order_currency = "INR",
                order_status = "ACTIVE",
                payment_session_id = $"session_{ordId}"
            });
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, _, _, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: null, amount: 4m);
        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider,
            TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

        var res = await ctrl.CreateOrder(purchase.Id);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res));
        var json = TestCmsFixture.JsonBodyOf(res);
        Assert.False(json.GetProperty("reusedExistingOrder").GetBoolean());
        var createdOrderId = json.GetProperty("orderId").GetString();
        Assert.StartsWith("cms-", createdOrderId);

        var attempts = await db.CmsSubscriptionPaymentAttempts.AsNoTracking()
            .Where(x => x.SubscriptionPurchaseId == purchase.Id).ToListAsync();
        Assert.Single(attempts);
        Assert.Equal(createdOrderId, attempts[0].GatewayOrderId);
        Assert.Equal("ACTIVE", attempts[0].GatewayOrderStatus);
    }

    [Fact]
    public async Task ExistingAdminResumingActiveOrder_WithoutRestart_ReusesSameOrderAndSetsReusedExistingOrderTrue()
    {
        const string oldOrderId = "cms-active-existing-1";
        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{oldOrderId}",
                    order_id = oldOrderId,
                    order_amount = 7999m,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    payment_session_id = $"session_{oldOrderId}"
                });
            throw new InvalidOperationException($"Unexpected HTTP call {req.Method} {path}");
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, _, _, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 7999m);
        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider,
            TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

        var res = await ctrl.CreateOrder(purchase.Id, restart: false);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res));
        var json = TestCmsFixture.JsonBodyOf(res);
        Assert.Equal(oldOrderId, json.GetProperty("orderId").GetString());
        Assert.True(json.GetProperty("reusedExistingOrder").GetBoolean());
    }

    [Fact]
    public async Task ExistingAdminRestartingUnusableActiveOrder_TerminatesOldOrder_PreservesHistory_AndReturnsReusedFalse()
    {
        const string oldOrderId = "cms-unusable-active-4";
        var terminated = false;
        var patchCount = 0;
        var postCount = 0;
        string? newOrderId = null;

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{oldOrderId}",
                    order_id = oldOrderId,
                    order_amount = 7999m,
                    order_currency = "INR",
                    order_status = terminated ? "TERMINATED" : "ACTIVE",
                    payment_session_id = terminated ? null : $"session_{oldOrderId}"
                });
            if (req.Method == HttpMethod.Patch && path.EndsWith($"/orders/{oldOrderId}"))
            {
                patchCount++;
                terminated = true;
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{oldOrderId}",
                    order_id = oldOrderId,
                    order_status = "TERMINATION_REQUESTED"
                });
            }
            if (req.Method == HttpMethod.Post && path.EndsWith("/orders"))
            {
                postCount++;
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                newOrderId = JsonDocument.Parse(body).RootElement.GetProperty("order_id").GetString()!;
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{newOrderId}",
                    order_id = newOrderId,
                    order_amount = 7999m,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    payment_session_id = $"session_fresh_{newOrderId}"
                });
            }
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, plan, cred, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 7999m);
        var originalIdemKey = purchase.PaymentIdempotencyKey;

        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider,
            TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

        var res = await ctrl.CreateOrder(purchase.Id, restart: true);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res));

        var json = TestCmsFixture.JsonBodyOf(res);
        Assert.False(json.GetProperty("reusedExistingOrder").GetBoolean());
        Assert.True(json.GetProperty("originalOrderReplaced").GetBoolean());
        Assert.Equal(newOrderId, json.GetProperty("orderId").GetString());
        Assert.NotEqual(oldOrderId, newOrderId);
        Assert.Equal(1, patchCount);
        Assert.Equal(1, postCount);

        var updated = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal(purchase.Id, updated.Id);
        Assert.Equal(plan.Id, updated.SubscriptionPlanId);
        Assert.Equal(7999m, updated.Amount);
        Assert.Equal(newOrderId, updated.GatewayOrderId);
        Assert.NotEqual(originalIdemKey, updated.PaymentIdempotencyKey);
        Assert.Equal(2, updated.PaymentAttemptCount);

        var attempts = await db.CmsSubscriptionPaymentAttempts.AsNoTracking()
            .Where(x => x.SubscriptionPurchaseId == purchase.Id)
            .OrderBy(x => x.AttemptNumber).ToListAsync();
        Assert.Equal(2, attempts.Count);
        Assert.Equal(oldOrderId, attempts[0].GatewayOrderId);
        Assert.Equal("Terminated", attempts[0].Status);
        Assert.Equal(cred.Id, attempts[0].CashfreeCredentialId);
        Assert.Equal(newOrderId, attempts[0].ReplacedByGatewayOrderId);
        Assert.Equal(newOrderId, attempts[1].GatewayOrderId);
        Assert.Equal("Pending", attempts[1].Status);
    }

    [Theory]
    [InlineData("EXPIRED", "Expired")]
    [InlineData("TERMINATED", "Terminated")]
    public async Task ExpiredAndTerminatedOrder_AllowsSafeReplacement_WhenNoUnresolvedPaymentsExist(string remoteOrderStatus, string expectedHistoryStatus)
    {
        const string oldOrderId = "cms-terminal-old-1";
        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(new[] { new { cf_payment_id = "cf_failed_1", order_id = oldOrderId, payment_amount = 999m, payment_currency = "INR", payment_status = "FAILED" } });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_amount = 999m, order_currency = "INR", order_status = remoteOrderStatus });
            if (req.Method == HttpMethod.Post && path.EndsWith("/orders"))
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                var ordId = JsonDocument.Parse(body).RootElement.GetProperty("order_id").GetString()!;
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{ordId}", order_id = ordId, order_amount = 999m, order_currency = "INR", order_status = "ACTIVE", payment_session_id = $"session_{ordId}" });
            }
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, _, _, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 999m, purchaseType: "Renewal", activeSubscriptionExists: true);
        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider, TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

        var res = await ctrl.CreateOrder(purchase.Id, restart: false);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res));
        Assert.False(TestCmsFixture.JsonBodyOf(res).GetProperty("reusedExistingOrder").GetBoolean());

        var oldAttempt = await db.CmsSubscriptionPaymentAttempts.AsNoTracking().SingleAsync(x => x.GatewayOrderId == oldOrderId);
        Assert.Equal(expectedHistoryStatus, oldAttempt.Status);
    }

    [Fact]
    public async Task TerminationRequestedAndPendingPayment_BlockReplacementWith409()
    {
        foreach (var (orderStatus, paymentStatus) in new[] { ("TERMINATION_REQUESTED", "FAILED"), ("EXPIRED", "PENDING") })
        {
            const string oldOrderId = "cms-blocked-replace-1";
            var postCalled = false;
            using var fixture = new TestCmsFixture("Live", httpResponder: req =>
            {
                var path = req.RequestUri?.AbsolutePath ?? "";
                if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                    return StubHttpMessageHandler.Json(new[] { new { cf_payment_id = "cf_p_pending", order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = paymentStatus } });
                if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                    return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_amount = 7999m, order_currency = "INR", order_status = orderStatus });
                if (req.Method == HttpMethod.Post) postCalled = true;
                return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
            });

            using var scope = fixture.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var (hosp, admin, _, _, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 7999m);
            var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider, TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

            var res = await ctrl.CreateOrder(purchase.Id, restart: true);
            Assert.Equal(409, TestCmsFixture.StatusCodeOf(res));
            Assert.False(postCalled);
            Assert.Equal(oldOrderId, (await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id)).GatewayOrderId);
        }
    }

    [Fact]
    public async Task PreviouslyPaidOrder_BothLocallyPaidAndRemotelySuccess_BlocksReplacementAndReconciles()
    {
        const string oldOrderId = "cms-already-paid-remote-1";
        var postCalled = false;
        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments/cf_pay_done_1"))
                return StubHttpMessageHandler.Json(new { cf_payment_id = "cf_pay_done_1", order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(new[] { new { cf_payment_id = "cf_pay_done_1", order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" } });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_amount = 7999m, order_currency = "INR", order_status = "PAID" });
            if (req.Method == HttpMethod.Post) postCalled = true;
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, _, _, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 7999m);
        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider, TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

        var res = await ctrl.CreateOrder(purchase.Id, restart: true);
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(res));
        Assert.False(postCalled);
        var json = TestCmsFixture.JsonBodyOf(res);
        Assert.True(json.GetProperty("alreadyPaid").GetBoolean());

        // Verified + activated cleanly without creating a second order.
        var paid = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal("Paid", paid.PaymentStatus);
        Assert.Equal("cf_pay_done_1", paid.GatewayPaymentId);
        Assert.NotNull(paid.ActivatedAt);
        Assert.Equal(1, await db.ClinicSubscriptions.AsNoTracking().CountAsync(x => x.HospitalId == hosp.Id));

        // Second call when locally Paid also rejects 409 without touching Cashfree.
        var secondRes = await ctrl.CreateOrder(purchase.Id, restart: true);
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(secondRes));
    }

    [Fact]
    public async Task ConcurrentRestartRequests_CreateAtMostOneReplacementOrder()
    {
        const string oldOrderId = "cms-concurrent-restart-1";
        var terminated = false;
        var postCalls = new ConcurrentBag<string>();
        var firstGetArrivals = 0;
        using var bothArrived = new ManualResetEventSlim(false);

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
            {
                if (!terminated && Interlocked.Increment(ref firstGetArrivals) == 1)
                    bothArrived.Wait(TimeSpan.FromSeconds(5));
                else
                    bothArrived.Set();

                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_amount = 7999m, order_currency = "INR", order_status = terminated ? "TERMINATED" : "ACTIVE", payment_session_id = "sess_old" });
            }
            if (req.Method == HttpMethod.Patch && path.EndsWith($"/orders/{oldOrderId}"))
            {
                terminated = true;
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_status = "TERMINATED" });
            }
            if (req.Method == HttpMethod.Post && path.EndsWith("/orders"))
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                var ordId = JsonDocument.Parse(body).RootElement.GetProperty("order_id").GetString()!;
                postCalls.Add(ordId);
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{ordId}", order_id = ordId, order_amount = 7999m, order_currency = "INR", order_status = "ACTIVE", payment_session_id = $"sess_{ordId}" });
            }
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        int purchaseId, adminId, hospId;
        string email;
        using (var seed = fixture.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            var (hosp, admin, _, _, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 7999m);
            purchaseId = purchase.Id; adminId = admin.Id; hospId = hosp.Id; email = admin.Email!;
        }

        async Task<(int Status, string? OrderId)> RunRestartAsync()
        {
            using var s = fixture.CreateScope();
            var ctrl = TestCmsFixture.CreateCmsCashfreeController(s.ServiceProvider, TestCmsFixture.MakeUser(adminId, "Admin", hospId, email: email));
            var r = await ctrl.CreateOrder(purchaseId, restart: true);
            var code = TestCmsFixture.StatusCodeOf(r);
            var body = TestCmsFixture.JsonBodyOf(r);
            return (code, body.TryGetProperty("orderId", out var o) ? o.GetString() : null);
        }

        var results = await Task.WhenAll(Task.Run(RunRestartAsync), Task.Run(RunRestartAsync));
        Assert.True(results.Count(r => r.Status == 200) == 1 && results.Count(r => r.Status == 409) == 1,
            $"Expected 1x200 and 1x409, got statuses: [{string.Join(", ", results.Select(r => $"{r.Status}:{r.OrderId}"))}]\n{fixture.DumpLogs()}");
        Assert.Single(postCalls);
    }

    [Fact]
    public async Task CashfreeApiTimeout_PreservesOriginalOrderIdentity_AndDuplicateRetryRecoversLostCreateResponse()
    {
        // 1. API timeout during inspection/restart preserves old order identity and returns 502.
        const string oldOrderId = "cms-timeout-order-1";
        using (var timeoutFixture = new TestCmsFixture("Live", httpResponder: _ => throw new TaskCanceledException("Simulated timeout")))
        {
            using var s = timeoutFixture.CreateScope();
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            var (hosp, admin, _, _, purchase) = SeedPendingPurchase(timeoutFixture, db, existingOrderId: oldOrderId, amount: 7999m);
            var ctrl = TestCmsFixture.CreateCmsCashfreeController(s.ServiceProvider, TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

            var timeoutRes = await ctrl.CreateOrder(purchase.Id, restart: true);
            Assert.Equal(502, TestCmsFixture.StatusCodeOf(timeoutRes));
            var persisted = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
            Assert.Equal(oldOrderId, persisted.GatewayOrderId);
            Assert.Equal($"session_{oldOrderId}", persisted.PaymentSessionId);
        }

        // 2. Lost response after replacement identity persisted: duplicate retry recovers same replacement order without creating another.
        const string replacementOrderId = "cms-lost-response-replacement-1";
        using var recoverFixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{replacementOrderId}/payments"))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{replacementOrderId}"))
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{replacementOrderId}",
                    order_id = replacementOrderId,
                    order_amount = 7999m,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    payment_session_id = "recovered_session_xyz"
                });
            throw new InvalidOperationException($"Should not POST another order: {req.Method} {path}");
        });

        using var rScope = recoverFixture.CreateScope();
        var rDb = rScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rHosp, rAdmin, _, _, rPurchase) = SeedPendingPurchase(recoverFixture, rDb, existingOrderId: replacementOrderId, amount: 7999m);
        rPurchase.CfOrderId = null;
        rPurchase.PaymentSessionId = null;
        rDb.SaveChanges();

        var rCtrl = TestCmsFixture.CreateCmsCashfreeController(rScope.ServiceProvider, TestCmsFixture.MakeUser(rAdmin.Id, "Admin", rHosp.Id, email: rAdmin.Email!));
        var recoveredRes = await rCtrl.CreateOrder(rPurchase.Id, restart: false);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recoveredRes));
        var rJson = TestCmsFixture.JsonBodyOf(recoveredRes);
        Assert.Equal(replacementOrderId, rJson.GetProperty("orderId").GetString());
        Assert.Equal("recovered_session_xyz", rJson.GetProperty("paymentSessionId").GetString());
        Assert.True(rJson.GetProperty("reusedExistingOrder").GetBoolean());
    }

    [Fact]
    public async Task LateWebhookForOldReplacedOrder_UsesOldPinnedCredential_ActivatesOnce_AndRejectsDuplicateAfterNewOrderPaid()
    {
        const string oldOrderId = "cms-old-order-cred1";
        const string oldPaymentId = "cf_pay_old_late_1";
        string? newOrderId = null;

        // Scenario A: Admin rotated to Cred v2 and created newOrderId, then late webhook arrives for oldOrderId (using Cred v1).
        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments/{oldPaymentId}"))
                return StubHttpMessageHandler.Json(new { cf_payment_id = oldPaymentId, order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(new[] { new { cf_payment_id = oldPaymentId, order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" } });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_amount = 7999m, order_currency = "INR", order_status = "PAID" });
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, _, cred1, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 7999m);

        // Rotate CMS owner credential to v2 (retiring cred1 1 day ago) and create replacement order on cred2.
        cred1.IsActive = false;
        cred1.RetiredAt = DateTime.UtcNow.AddHours(-1);
        var cred2 = new CashfreeMerchantCredential
        {
            Provider = CashfreeMerchantCredential.ProviderCashfree,
            MerchantType = CashfreeMerchantCredential.MerchantTypeCms,
            HospitalId = null,
            Mode = "Live",
            EncryptedAppId = fixture.CredentialStore.Encrypt("CF_APP_CMS_V2"),
            EncryptedSecretKey = fixture.CredentialStore.Encrypt(CmsSecret2),
            Version = 2,
            IsActive = true,
            IsVerified = true,
            CreatedAt = DateTime.UtcNow
        };
        db.CashfreeMerchantCredentials.Add(cred2);
        db.SaveChanges();

        newOrderId = "cms-replacement-order-cred2";
        db.CmsSubscriptionPaymentAttempts.AddRange(
            new CmsSubscriptionPaymentAttempt
            {
                SubscriptionPurchaseId = purchase.Id,
                HospitalId = hosp.Id,
                AdminUserId = admin.Id,
                AttemptNumber = 1,
                GatewayMode = "Live",
                CashfreeCredentialId = cred1.Id,
                GatewayOrderId = oldOrderId,
                PaymentIdempotencyKey = purchase.PaymentIdempotencyKey!.Value,
                CfOrderId = purchase.CfOrderId,
                Amount = 7999m,
                Currency = "INR",
                Status = "Terminated",
                SupersededAtUtc = DateTime.UtcNow,
                ReplacedByGatewayOrderId = newOrderId
            },
            new CmsSubscriptionPaymentAttempt
            {
                SubscriptionPurchaseId = purchase.Id,
                HospitalId = hosp.Id,
                AdminUserId = admin.Id,
                AttemptNumber = 2,
                GatewayMode = "Live",
                CashfreeCredentialId = cred2.Id,
                GatewayOrderId = newOrderId,
                PaymentIdempotencyKey = Guid.NewGuid(),
                CfOrderId = $"cf_{newOrderId}",
                PaymentSessionId = $"session_{newOrderId}",
                Amount = 7999m,
                Currency = "INR",
                Status = "Pending"
            });

        purchase.GatewayOrderId = newOrderId;
        purchase.CashfreeCredentialId = cred2.Id;
        purchase.CfOrderId = $"cf_{newOrderId}";
        purchase.PaymentSessionId = $"session_{newOrderId}";
        purchase.PaymentAttemptCount = 2;
        db.SaveChanges();

        // Deliver late webhook for oldOrderId (Cashfree webhook signed with current secret or cred1; inbox verifies signature using cred2/active or cred1).
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var lateRaw = JsonSerializer.Serialize(new
        {
            event_type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = oldOrderId, order_amount = 7999m, order_currency = "INR" },
                payment = new { cf_payment_id = oldPaymentId, payment_status = "SUCCESS", payment_amount = 7999m, payment_currency = "INR" }
            }
        });
        var whCtrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        whCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(lateRaw, TestCmsFixture.SignWebhook(CmsSecret2, lateRaw, ts), ts.ToString());
        var whRes = await whCtrl.Receive("Live");
        Assert.True(TestCmsFixture.StatusCodeOf(whRes) == 200,
            $"Expected 200 on late old-order webhook, got {TestCmsFixture.StatusCodeOf(whRes)}: {TestCmsFixture.JsonBodyOf(whRes)}\n{fixture.DumpLogs()}");

        // Verified once, pinned back to paying oldOrderId + cred1, replacement attempt superseded cleanly (no payment attached to newOrderId).
        var settled = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal("Paid", settled.PaymentStatus);
        Assert.Equal(oldOrderId, settled.GatewayOrderId);
        Assert.Equal(cred1.Id, settled.CashfreeCredentialId);
        Assert.Equal(oldPaymentId, settled.GatewayPaymentId);
        Assert.NotNull(settled.ActivatedAt);
        Assert.Equal(1, await db.ClinicSubscriptions.AsNoTracking().CountAsync(x => x.HospitalId == hosp.Id));

        var replacementAttempt = await db.CmsSubscriptionPaymentAttempts.AsNoTracking().SingleAsync(x => x.GatewayOrderId == newOrderId);
        Assert.Null(replacementAttempt.GatewayPaymentId);
        Assert.Equal("Superseded", replacementAttempt.Status);
    }

    [Fact]
    public async Task LateVerifyRequestForOldOrder_ReconcilesWithOldPinnedCredentialWithoutDoubleActivation()
    {
        const string oldOrderId = "cms-old-verify-1";
        const string oldPayId = "cf_pay_old_verify_1";
        const string newOrderId = "cms-new-verify-2";

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{newOrderId}/payments"))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{newOrderId}"))
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{newOrderId}", order_id = newOrderId, order_amount = 7999m, order_currency = "INR", order_status = "ACTIVE" });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments/{oldPayId}"))
                return StubHttpMessageHandler.Json(new { cf_payment_id = oldPayId, order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(new[] { new { cf_payment_id = oldPayId, order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" } });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_amount = 7999m, order_currency = "INR", order_status = "PAID" });
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, _, cred1, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: oldOrderId, amount: 7999m);

        db.CmsSubscriptionPaymentAttempts.AddRange(
            new CmsSubscriptionPaymentAttempt
            {
                SubscriptionPurchaseId = purchase.Id,
                HospitalId = hosp.Id,
                AdminUserId = admin.Id,
                AttemptNumber = 1,
                GatewayMode = "Live",
                CashfreeCredentialId = cred1.Id,
                GatewayOrderId = oldOrderId,
                PaymentIdempotencyKey = purchase.PaymentIdempotencyKey!.Value,
                CfOrderId = purchase.CfOrderId,
                Amount = 7999m,
                Currency = "INR",
                Status = "Terminated",
                ReplacedByGatewayOrderId = newOrderId
            },
            new CmsSubscriptionPaymentAttempt
            {
                SubscriptionPurchaseId = purchase.Id,
                HospitalId = hosp.Id,
                AdminUserId = admin.Id,
                AttemptNumber = 2,
                GatewayMode = "Live",
                CashfreeCredentialId = cred1.Id,
                GatewayOrderId = newOrderId,
                PaymentIdempotencyKey = Guid.NewGuid(),
                CfOrderId = $"cf_{newOrderId}",
                Amount = 7999m,
                Currency = "INR",
                Status = "Pending"
            });
        purchase.GatewayOrderId = newOrderId;
        purchase.CfOrderId = $"cf_{newOrderId}";
        purchase.PaymentAttemptCount = 2;
        db.SaveChanges();

        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider,
            TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));
        var verifyRes = await ctrl.Verify(new VerifyCmsCashfreePaymentDto { PurchaseId = purchase.Id });
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(verifyRes));
        var json = TestCmsFixture.JsonBodyOf(verifyRes);
        Assert.True(json.GetProperty("reconciledOlderOrder").GetBoolean());
        Assert.Equal(oldOrderId, json.GetProperty("orderId").GetString());
        Assert.Equal(oldPayId, json.GetProperty("gatewayPaymentId").GetString());
        Assert.Equal(1, await db.ClinicSubscriptions.AsNoTracking().CountAsync(x => x.HospitalId == hosp.Id));
    }

    [Fact]
    public async Task LatePaymentOnOldOrderAfterNewOrderAlreadyPaid_DoesNotOverwriteOrDoubleActivate_MarksDuplicateReviewRequired()
    {
        const string oldOrderId = "cms-old-dup-1";
        const string oldPayId = "cf_pay_old_dup_1";
        const string newOrderId = "cms-new-winner-2";
        const string newPayId = "cf_pay_new_winner_2";

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments/{oldPayId}"))
                return StubHttpMessageHandler.Json(new { cf_payment_id = oldPayId, order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}/payments"))
                return StubHttpMessageHandler.Json(new[] { new { cf_payment_id = oldPayId, order_id = oldOrderId, payment_amount = 7999m, payment_currency = "INR", payment_status = "SUCCESS" } });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{oldOrderId}"))
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{oldOrderId}", order_id = oldOrderId, order_amount = 7999m, order_currency = "INR", order_status = "PAID" });
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, plan, cred, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: newOrderId, amount: 7999m);

        purchase.PaymentStatus = "Paid";
        purchase.GatewayPaymentId = newPayId;
        purchase.TransactionReference = newPayId;
        purchase.IsGatewayPaymentVerified = true;
        purchase.GatewayVerifiedAt = DateTime.UtcNow;
        purchase.PaidAt = DateTime.UtcNow;
        purchase.ActivatedAt = DateTime.UtcNow;
        purchase.PaymentAttemptCount = 2;

        db.ClinicSubscriptions.Add(new ClinicSubscription
        {
            HospitalId = hosp.Id,
            SubscriptionPlanId = plan.Id,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddMonths(12),
            Amount = 7999m,
            Status = "Active",
            IncludesCms = true,
            PurchasedMaxBranches = 3,
            PurchasedDailyAppointmentLimit = 100,
            CreatedByUserId = admin.Id
        });

        db.CmsSubscriptionPaymentAttempts.AddRange(
            new CmsSubscriptionPaymentAttempt
            {
                SubscriptionPurchaseId = purchase.Id,
                HospitalId = hosp.Id,
                AdminUserId = admin.Id,
                AttemptNumber = 1,
                GatewayMode = "Live",
                CashfreeCredentialId = cred.Id,
                GatewayOrderId = oldOrderId,
                PaymentIdempotencyKey = Guid.NewGuid(),
                CfOrderId = $"cf_{oldOrderId}",
                Amount = 7999m,
                Currency = "INR",
                Status = "Terminated",
                SupersededAtUtc = DateTime.UtcNow.AddMinutes(-5),
                ReplacedByGatewayOrderId = newOrderId
            },
            new CmsSubscriptionPaymentAttempt
            {
                SubscriptionPurchaseId = purchase.Id,
                HospitalId = hosp.Id,
                AdminUserId = admin.Id,
                AttemptNumber = 2,
                GatewayMode = "Live",
                CashfreeCredentialId = cred.Id,
                GatewayOrderId = newOrderId,
                PaymentIdempotencyKey = purchase.PaymentIdempotencyKey!.Value,
                CfOrderId = purchase.CfOrderId,
                GatewayPaymentId = newPayId,
                IsGatewayPaymentVerified = true,
                Amount = 7999m,
                Currency = "INR",
                Status = "Paid",
                GatewayOrderStatus = "PAID"
            });
        db.SaveChanges();

        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var raw = JsonSerializer.Serialize(new
        {
            event_type = "PAYMENT_SUCCESS_WEBHOOK",
            data = new
            {
                order = new { order_id = oldOrderId, order_amount = 7999m, order_currency = "INR" },
                payment = new { cf_payment_id = oldPayId, payment_status = "SUCCESS", payment_amount = 7999m, payment_currency = "INR" }
            }
        });
        var whCtrl = TestCmsFixture.CreateCmsWebhookController(scope.ServiceProvider);
        whCtrl.ControllerContext.HttpContext = TestCmsFixture.BuildWebhookHttpContext(raw, TestCmsFixture.SignWebhook(CmsSecret1, raw, ts), ts.ToString());
        var res = await whCtrl.Receive("Live");

        Assert.Equal(409, TestCmsFixture.StatusCodeOf(res));
        Assert.Equal(1, await db.ClinicSubscriptions.AsNoTracking().CountAsync(x => x.HospitalId == hosp.Id));

        var winner = await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id);
        Assert.Equal(newOrderId, winner.GatewayOrderId);
        Assert.Equal(newPayId, winner.GatewayPaymentId);

        var oldAttempt = await db.CmsSubscriptionPaymentAttempts.AsNoTracking().SingleAsync(x => x.GatewayOrderId == oldOrderId);
        Assert.Equal("DuplicateReviewRequired", oldAttempt.Status);
        Assert.Equal(oldPayId, oldAttempt.GatewayPaymentId);
    }

    [Theory]
    [InlineData("NOT_ATTEMPTED")]
    [InlineData("INCOMPLETE")]
    [InlineData("USER_DROPPED")]
    [InlineData("FAILED")]
    public async Task AbandonedCheckoutOrTerminalUnsuccessfulAttempt_AllowsActiveResume_WithReusedTrue_AndExplicitRestart(
        string gatewayPaymentStatus)
    {
        // Reproduces Purchase #4 production case: UPI QR generated and closed without paying
        // (Cashfree Dashboard "Incomplete", order_status "ACTIVE", payment attempt NOT_ATTEMPTED / USER_DROPPED / FAILED).
        const string existingOrderId = "cms-b1b69219c63c430e807ee33abd003632";
        var terminated = false;
        var patchCalls = 0;
        var postCalls = new ConcurrentBag<string>();

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{existingOrderId}/payments"))
            {
                return StubHttpMessageHandler.Json(new[]
                {
                    new
                    {
                        cf_payment_id = "7329624766",
                        order_id = existingOrderId,
                        payment_amount = 7999m,
                        payment_currency = "INR",
                        payment_status = gatewayPaymentStatus
                    }
                });
            }
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{existingOrderId}"))
            {
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{existingOrderId}",
                    order_id = existingOrderId,
                    order_amount = 7999m,
                    order_currency = "INR",
                    order_status = terminated ? "TERMINATED" : "ACTIVE",
                    payment_session_id = terminated ? null : "session_qr_7999"
                });
            }
            if (req.Method == HttpMethod.Patch && path.EndsWith($"/orders/{existingOrderId}"))
            {
                patchCalls++;
                terminated = true;
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{existingOrderId}",
                    order_id = existingOrderId,
                    order_status = "TERMINATED"
                });
            }
            if (req.Method == HttpMethod.Post && path.EndsWith("/orders"))
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                var ordId = JsonDocument.Parse(body).RootElement.GetProperty("order_id").GetString()!;
                postCalls.Add(ordId);
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{ordId}",
                    order_id = ordId,
                    order_amount = 7999m,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    payment_session_id = $"session_{ordId}"
                });
            }
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, admin, _, _, purchase) = SeedPendingPurchase(fixture, db, existingOrderId: existingOrderId, amount: 7999m);
        var ctrl = TestCmsFixture.CreateCmsCashfreeController(scope.ServiceProvider,
            TestCmsFixture.MakeUser(admin.Id, "Admin", hosp.Id, email: admin.Email!));

        // 1. Verify when user closed checkout reports structured retryable 409 without marking purchase Failed.
        var verifyClosedRes = await ctrl.Verify(new VerifyCmsCashfreePaymentDto { PurchaseId = purchase.Id });
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(verifyClosedRes));
        var verifyJson = TestCmsFixture.JsonBodyOf(verifyClosedRes);
        Assert.False(verifyJson.GetProperty("hasPendingTransaction").GetBoolean());
        Assert.False(verifyJson.GetProperty("requiresReconciliation").GetBoolean());
        Assert.True(verifyJson.GetProperty("canResumePayment").GetBoolean());
        Assert.True(verifyJson.GetProperty("canRestartPayment").GetBoolean());
        Assert.Equal("Pending", (await db.SubscriptionPurchases.AsNoTracking().SingleAsync(x => x.Id == purchase.Id)).PaymentStatus);

        // 2. Reconcile endpoint confirms retry is safe.
        var reconcileRes = await ctrl.ReconcilePaymentStatus(purchase.Id);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(reconcileRes));
        var reconcileJson = TestCmsFixture.JsonBodyOf(reconcileRes);
        Assert.False(reconcileJson.GetProperty("requiresReconciliation").GetBoolean());
        Assert.True(reconcileJson.GetProperty("canResumePayment").GetBoolean());
        Assert.True(reconcileJson.GetProperty("canRestartPayment").GetBoolean());
        Assert.Equal("ACTIVE", reconcileJson.GetProperty("gatewayOrderStatus").GetString());
        Assert.Equal(gatewayPaymentStatus, reconcileJson.GetProperty("gatewayTransactionStatus").GetString());

        // 3. Resume Payment (restart: false) succeeds with HTTP 200, reuses ACTIVE order, and sets reusedExistingOrder = true.
        var resumeRes = await ctrl.CreateOrder(purchase.Id, restart: false);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(resumeRes));
        var resumeJson = TestCmsFixture.JsonBodyOf(resumeRes);
        Assert.Equal(existingOrderId, resumeJson.GetProperty("orderId").GetString());
        Assert.Equal("session_qr_7999", resumeJson.GetProperty("paymentSessionId").GetString());
        Assert.True(resumeJson.GetProperty("reusedExistingOrder").GetBoolean());
        Assert.Equal(0, patchCalls);
        Assert.Empty(postCalls);

        // 4. Explicit Restart Payment Session (restart: true) terminates old order, preserves history, creates fresh order with reusedExistingOrder = false.
        var restartRes = await ctrl.CreateOrder(purchase.Id, restart: true);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(restartRes));
        var restartJson = TestCmsFixture.JsonBodyOf(restartRes);
        var newOrderId = restartJson.GetProperty("orderId").GetString();
        Assert.NotEqual(existingOrderId, newOrderId);
        Assert.Equal($"session_{newOrderId}", restartJson.GetProperty("paymentSessionId").GetString());
        Assert.False(restartJson.GetProperty("reusedExistingOrder").GetBoolean());
        Assert.Equal(1, patchCalls);
        Assert.Single(postCalls);
        Assert.Equal(2, await db.CmsSubscriptionPaymentAttempts.AsNoTracking().CountAsync(x => x.SubscriptionPurchaseId == purchase.Id));
    }

    [Fact]
    public async Task GenuinePendingPaymentAttempt_BlocksResumeAndRestart_ThenReconcileHandlesResolutionToDroppedOrSuccess()
    {
        // Case A: PENDING transaction transitions to USER_DROPPED -> Reconcile unlocks Resume cleanly.
        const string orderA = "cms-pending-then-dropped-1";
        var txStatusA = "PENDING";
        var postCountA = 0;

        using (var fixtureA = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{orderA}/payments"))
            {
                return StubHttpMessageHandler.Json(new[]
                {
                    new { cf_payment_id = "cf_pend_a1", order_id = orderA, payment_amount = 7999m, payment_currency = "INR", payment_status = txStatusA }
                });
            }
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{orderA}"))
            {
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderA}",
                    order_id = orderA,
                    order_amount = 7999m,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    payment_session_id = "session_pend_a1"
                });
            }
            if (req.Method is { } m && (m == HttpMethod.Post || m == HttpMethod.Patch))
                postCountA++;
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        }))
        {
            using var scopeA = fixtureA.CreateScope();
            var dbA = scopeA.ServiceProvider.GetRequiredService<AppDbContext>();
            var (hospA, adminA, _, _, purchaseA) = SeedPendingPurchase(fixtureA, dbA, existingOrderId: orderA, amount: 7999m);
            var ctrlA = TestCmsFixture.CreateCmsCashfreeController(scopeA.ServiceProvider,
                TestCmsFixture.MakeUser(adminA.Id, "Admin", hospA.Id, email: adminA.Email!));

            // Both Resume and Restart are blocked 409 while PENDING.
            var blockedResume = await ctrlA.CreateOrder(purchaseA.Id, restart: false);
            Assert.Equal(409, TestCmsFixture.StatusCodeOf(blockedResume));
            var blockedJson = TestCmsFixture.JsonBodyOf(blockedResume);
            Assert.True(blockedJson.GetProperty("hasPendingTransaction").GetBoolean());
            Assert.True(blockedJson.GetProperty("requiresReconciliation").GetBoolean());
            Assert.False(blockedJson.GetProperty("canResumePayment").GetBoolean());
            Assert.False(blockedJson.GetProperty("canRestartPayment").GetBoolean());

            var blockedRestart = await ctrlA.CreateOrder(purchaseA.Id, restart: true);
            Assert.Equal(409, TestCmsFixture.StatusCodeOf(blockedRestart));
            Assert.Equal(0, postCountA);

            // Reconcile while PENDING keeps requiresReconciliation = true and buttons disabled.
            var recPending = await ctrlA.ReconcilePaymentStatus(purchaseA.Id);
            Assert.Equal(200, TestCmsFixture.StatusCodeOf(recPending));
            var recPendingJson = TestCmsFixture.JsonBodyOf(recPending);
            Assert.True(recPendingJson.GetProperty("hasPendingTransaction").GetBoolean());
            Assert.True(recPendingJson.GetProperty("requiresReconciliation").GetBoolean());
            Assert.False(recPendingJson.GetProperty("canResumePayment").GetBoolean());

            // Cashfree finalizes transaction as USER_DROPPED -> Reconcile clears blocker and unlocks Resume!
            txStatusA = "USER_DROPPED";
            var recDropped = await ctrlA.GetStatus(purchaseA.Id, refresh: true);
            Assert.Equal(200, TestCmsFixture.StatusCodeOf(recDropped));
            var recDroppedJson = TestCmsFixture.JsonBodyOf(recDropped);
            Assert.False(recDroppedJson.GetProperty("hasPendingTransaction").GetBoolean());
            Assert.False(recDroppedJson.GetProperty("requiresReconciliation").GetBoolean());
            Assert.True(recDroppedJson.GetProperty("canResumePayment").GetBoolean());
            Assert.True(recDroppedJson.GetProperty("canRestartPayment").GetBoolean());

            var resumedOk = await ctrlA.CreateOrder(purchaseA.Id, restart: false);
            Assert.Equal(200, TestCmsFixture.StatusCodeOf(resumedOk));
            Assert.True(TestCmsFixture.JsonBodyOf(resumedOk).GetProperty("reusedExistingOrder").GetBoolean());
        }

        // Case B: PENDING transaction settles to SUCCESS -> Reconcile activates subscription once without creating new order!
        const string orderB = "cms-pending-then-success-2";
        const string payB = "cf_pend_success_2";
        var txStatusB = "PENDING";

        using var fixtureB = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{orderB}/payments/{payB}"))
                return StubHttpMessageHandler.Json(new { cf_payment_id = payB, order_id = orderB, payment_amount = 7999m, payment_currency = "INR", payment_status = txStatusB });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{orderB}/payments"))
                return StubHttpMessageHandler.Json(new[] { new { cf_payment_id = payB, order_id = orderB, payment_amount = 7999m, payment_currency = "INR", payment_status = txStatusB } });
            if (req.Method == HttpMethod.Get && path.EndsWith($"/orders/{orderB}"))
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{orderB}", order_id = orderB, order_amount = 7999m, order_currency = "INR", order_status = txStatusB == "SUCCESS" ? "PAID" : "ACTIVE" });
            return StubHttpMessageHandler.Json(new { }, HttpStatusCode.NotFound);
        });

        using var scopeB = fixtureB.CreateScope();
        var dbB = scopeB.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hospB, adminB, _, _, purchaseB) = SeedPendingPurchase(fixtureB, dbB, existingOrderId: orderB, amount: 7999m);
        var ctrlB = TestCmsFixture.CreateCmsCashfreeController(scopeB.ServiceProvider,
            TestCmsFixture.MakeUser(adminB.Id, "Admin", hospB.Id, email: adminB.Email!));

        txStatusB = "SUCCESS";
        var recSuccess = await ctrlB.ReconcilePaymentStatus(purchaseB.Id);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recSuccess));
        var recSuccessJson = TestCmsFixture.JsonBodyOf(recSuccess);
        Assert.True(recSuccessJson.GetProperty("paymentConfirmed").GetBoolean());
        Assert.Equal("Paid", recSuccessJson.GetProperty("paymentStatus").GetString());
        Assert.True(recSuccessJson.GetProperty("subscriptionActivated").GetBoolean());
        Assert.Equal(1, await dbB.ClinicSubscriptions.AsNoTracking().CountAsync(x => x.HospitalId == hospB.Id));

        // Subsequent Resume/Restart must block 409 without charging again.
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(await ctrlB.CreateOrder(purchaseB.Id, restart: false)));
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(await ctrlB.CreateOrder(purchaseB.Id, restart: true)));
    }
}
