using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Controllers;
using AuthDemo.Data;
using AuthDemo.DTOs;
using AuthDemo.Models;
using AuthDemo.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AuthDemo.Tests;

public sealed class HospitalPaymentBillingRegressionTests
{
    private const string HospSecret = "cfsk_hosp_regression_secret_999111";

    private static Func<HttpRequestMessage, HttpResponseMessage> MockHospitalCashfreeResponder(
        decimal expectedAmount,
        string sessionPrefix = "session_hosp_reg")
    {
        return req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Post && path.EndsWith("/orders", StringComparison.OrdinalIgnoreCase))
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                var reqJson = JsonDocument.Parse(body).RootElement;
                var orderId = reqJson.GetProperty("order_id").GetString()!;
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderId}",
                    order_id = orderId,
                    order_amount = expectedAmount,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o"),
                    payment_session_id = $"{sessionPrefix}_{orderId}"
                });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/payments", StringComparison.OrdinalIgnoreCase))
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var orderId = segments[^2];
                return StubHttpMessageHandler.Json(new[]
                {
                    new
                    {
                        cf_payment_id = $"cf_pay_{orderId}",
                        order_id = orderId,
                        payment_amount = expectedAmount,
                        payment_currency = "INR",
                        payment_status = "SUCCESS"
                    }
                });
            }

            if (req.Method == HttpMethod.Get && path.Contains("/payments/", StringComparison.OrdinalIgnoreCase))
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var orderId = segments[^3];
                var paymentId = segments[^1];
                return StubHttpMessageHandler.Json(new
                {
                    cf_payment_id = paymentId,
                    order_id = orderId,
                    payment_amount = expectedAmount,
                    payment_currency = "INR",
                    payment_status = "SUCCESS"
                });
            }

            if (req.Method == HttpMethod.Get && path.Contains("/orders/", StringComparison.OrdinalIgnoreCase))
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var orderId = segments[^1];
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderId}",
                    order_id = orderId,
                    order_amount = expectedAmount,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o")
                });
            }

            return StubHttpMessageHandler.Json(new { }, System.Net.HttpStatusCode.NotFound);
        };
    }

    [Theory]
    [InlineData("OP")]
    [InlineData("Lab")]
    [InlineData("Pharmacy")]
    public async Task ManualCashPayment_SucceedsAcrossOpLabAndPharmacy_AndPreventsDuplicateOverpayment(string billingType)
    {
        const decimal amount = 450m;
        using var fixture = new TestCmsFixture("Live");
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var (hosp, branch, _, _, appt, bill) = fixture.SeedHospitalInvoice(
            db, suffix: $"CASH-{billingType}", amount: amount, billingType: billingType);

        // Include a captured Cashfree link with full ledger mapping (exact scenario that hit MySQL Error 1267).
        var existingBillTx = new BillingPaymentTransaction
        {
            BillingId = bill.Id,
            HospitalId = hosp.Id,
            BranchId = branch.Id,
            Amount = 150m,
            PaymentMethod = "Cashfree",
            ReferenceNumber = $"cf_link_pay_{billingType}",
            Status = "Paid",
            PaidAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };
        db.BillingPaymentTransactions.Add(existingBillTx);
        db.SaveChanges();

        var linkOrder = new HospitalPaymentOrder
        {
            LocalOrderId = Guid.NewGuid().ToString("N"),
            HospitalId = hosp.Id,
            BillingId = bill.Id,
            PatientId = bill.PatientId,
            BranchId = branch.Id,
            Amount = 150m,
            Currency = "INR",
            Mode = "Live",
            Status = "Captured",
            GatewayOrderId = $"link_ord_{billingType}",
            GatewayPaymentId = existingBillTx.ReferenceNumber!,
            PaidAt = DateTime.UtcNow
        };
        db.HospitalPaymentOrders.Add(linkOrder);
        db.SaveChanges();

        var existingHospTx = new HospitalPaymentTransaction
        {
            HospitalId = hosp.Id,
            BillingId = bill.Id,
            BillingPaymentTransactionId = existingBillTx.Id,
            HospitalPaymentOrderId = linkOrder.Id,
            GatewayPaymentId = existingBillTx.ReferenceNumber!,
            GatewayOrderId = linkOrder.GatewayOrderId!,
            Amount = 150m,
            Mode = "Live",
            Status = "Captured",
            PaymentSource = "Order",
            CapturedAt = DateTime.UtcNow
        };
        db.HospitalPaymentTransactions.Add(existingHospTx);
        db.SaveChanges();

        db.HospitalPaymentLinks.Add(new HospitalPaymentLink
        {
            HospitalId = hosp.Id,
            BillingId = bill.Id,
            BranchId = branch.Id,
            PatientId = bill.PatientId,
            TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            Provider = "Cashfree",
            Mode = "Live",
            Amount = 150m,
            PaidAmount = 150m,
            Currency = "INR",
            Status = "Paid",
            GatewayOrderId = linkOrder.GatewayOrderId,
            GatewayPaymentId = existingHospTx.GatewayPaymentId,
            HospitalPaymentOrderId = linkOrder.Id,
            HospitalPaymentTransactionId = existingHospTx.Id,
            PaidAtUtc = DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
        });
        db.SaveChanges();

        var role = billingType == "Pharmacy" ? "Pharmacist" : "Receptionist";
        var staffUser = TestCmsFixture.MakeUser(601, role, hosp.Id, branch.Id);
        var billingCtrl = TestCmsFixture.CreateBillingController(scope.ServiceProvider, staffUser);

        var payRes = await billingCtrl.UpdatePayment(bill.Id, new PatientPortalPaymentDto
        {
            PaymentMode = "Cash",
            Amount = 300m,
            ReferenceNumber = "Cash received at counter"
        });
        Assert.True(TestCmsFixture.StatusCodeOf(payRes) == 200,
            $"Expected 200 for {billingType} Cash payment, got {TestCmsFixture.StatusCodeOf(payRes)}: {TestCmsFixture.JsonBodyOf(payRes)}\n{fixture.DumpLogs()}");

        var paidBill = await db.Billings.AsNoTracking().SingleAsync(b => b.Id == bill.Id);
        Assert.Equal("Paid", paidBill.Status);

        if (billingType == "OP")
        {
            var paidAppt = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == appt.Id);
            Assert.Equal("Paid", paidAppt.PaymentStatus);
        }

        // Duplicate Cash payment after balance is 0 must be rejected cleanly with 409 Conflict (no overpayment or ledger corruption).
        var dupRes = await billingCtrl.UpdatePayment(bill.Id, new PatientPortalPaymentDto
        {
            PaymentMode = "Cash",
            Amount = 50m,
            ReferenceNumber = "Cash duplicate attempt"
        });
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(dupRes));
        Assert.Equal(2, await db.BillingPaymentTransactions.AsNoTracking().CountAsync(t => t.BillingId == bill.Id && t.Status == "Paid"));
    }

    [Theory]
    [InlineData("OP")]
    [InlineData("Lab")]
    [InlineData("Pharmacy")]
    public async Task CashfreeOrderAndVerify_SucceedsAcrossOpLabAndPharmacy_AndValidatesLocalOrderId(string billingType)
    {
        const decimal amount = 250m;
        var responder = MockHospitalCashfreeResponder(amount);
        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Get && path.EndsWith("/orders", StringComparison.OrdinalIgnoreCase))
                return StubHttpMessageHandler.Json(new { });
            if (req.Method == HttpMethod.Get && !path.Contains("/payments") && path.Contains("/orders/"))
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var ordId = segments[^1];
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{ordId}",
                    order_id = ordId,
                    order_amount = amount,
                    order_currency = "INR",
                    order_status = "PAID",
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o")
                });
            }
            return responder(req);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var (hosp, branch, _, _, _, bill) = fixture.SeedHospitalInvoice(
            db, suffix: $"CF-{billingType}", amount: amount, billingType: billingType);
        fixture.SeedSharedCredentials(db, hosp.Id, secretKey: HospSecret);

        var role = billingType == "Pharmacy" ? "Pharmacist" : "Receptionist";
        var user = TestCmsFixture.MakeUser(701, role, hosp.Id, branch.Id);
        var ctrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider, user);

        // 1. Missing LocalOrderId on /verify returns structured 400 BadRequest.
        var missingVerify = await ctrl.Verify(new HospitalPaymentsController.VerifyCashfreePaymentRequest
        {
            LocalOrderId = "   "
        }, CancellationToken.None);
        Assert.Equal(400, TestCmsFixture.StatusCodeOf(missingVerify));
        Assert.Contains("LocalOrderId", TestCmsFixture.JsonBodyOf(missingVerify).GetProperty("message").GetString() ?? "", StringComparison.OrdinalIgnoreCase);

        // 2. Create Cashfree payment order and verify exact LocalOrderId is returned.
        var createRes = await ctrl.CreateOrder(new CreateHospitalPaymentOrderDto
        {
            BillingId = bill.Id,
            Amount = amount,
            IdempotencyKey = $"idem_{billingType}_1"
        });
        Assert.True(TestCmsFixture.StatusCodeOf(createRes) == 200,
            $"Expected 200 on CreateOrder ({billingType}), got {TestCmsFixture.StatusCodeOf(createRes)}: {TestCmsFixture.JsonBodyOf(createRes)}\n{fixture.DumpLogs()}");

        var createJson = TestCmsFixture.JsonBodyOf(createRes);
        var localOrderId = createJson.TryGetProperty("localOrderId", out var loCamel)
            ? loCamel.GetString()
            : createJson.GetProperty("LocalOrderId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(localOrderId));
        Assert.True(createJson.GetProperty("paymentSessionId").GetString()!.Contains(localOrderId, StringComparison.Ordinal));

        // 3. Call /verify with LocalOrderId (including surrounding whitespace) and empty CashfreePaymentId -> 200 + Paid.
        var verifyRes = await ctrl.Verify(new HospitalPaymentsController.VerifyCashfreePaymentRequest
        {
            LocalOrderId = $" {localOrderId} ",
            CashfreePaymentId = "  "
        }, CancellationToken.None);
        Assert.True(TestCmsFixture.StatusCodeOf(verifyRes) == 200,
            $"Expected 200 on Verify ({billingType}), got {TestCmsFixture.StatusCodeOf(verifyRes)}: {TestCmsFixture.JsonBodyOf(verifyRes)}\n{fixture.DumpLogs()}");

        var updatedBill = await db.Billings.AsNoTracking().SingleAsync(b => b.Id == bill.Id);
        Assert.Equal("Paid", updatedBill.Status);

        // 4. Duplicate payment attempt on already-paid bill is blocked (409) without creating extra orders/ledgers.
        var secondCreate = await ctrl.CreateOrder(new CreateHospitalPaymentOrderDto
        {
            BillingId = bill.Id,
            Amount = amount,
            IdempotencyKey = $"idem_{billingType}_2"
        });
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(secondCreate));
        Assert.Equal(1, await db.HospitalPaymentOrders.AsNoTracking().CountAsync(o => o.BillingId == bill.Id));
        Assert.Equal(1, await db.BillingPaymentTransactions.AsNoTracking().CountAsync(t => t.BillingId == bill.Id && t.Status == "Paid"));
    }

    [Fact]
    public async Task ReservationConflict_RollsBackCleanlyWithoutOrphanedOrders_OrPollutedContext()
    {
        using var fixture = new TestCmsFixture("Live");
        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var (hosp, branch, _, _, _, bill) = fixture.SeedHospitalInvoice(db, suffix: "ROLLBACK", amount: 100m, billingType: "OP");
        fixture.SeedSharedCredentials(db, hosp.Id, secretKey: HospSecret);

        // Seed an unallocated Paid Cashfree link (corrupt ledger state) to force reservation failure & rollback.
        db.HospitalPaymentLinks.Add(new HospitalPaymentLink
        {
            HospitalId = hosp.Id,
            BillingId = bill.Id,
            BranchId = branch.Id,
            PatientId = bill.PatientId,
            TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            Provider = "Cashfree",
            Mode = "Live",
            Amount = 100m,
            PaidAmount = 100m,
            Currency = "INR",
            Status = "Paid",
            GatewayPaymentId = null, // missing allocation evidence -> forces conflict rollback
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1)
        });
        db.SaveChanges();

        var user = TestCmsFixture.MakeUser(801, "Receptionist", hosp.Id, branch.Id);
        var payCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider, user);
        var orderRes = await payCtrl.CreateOrder(new CreateHospitalPaymentOrderDto
        {
            BillingId = bill.Id,
            Amount = 100m,
            IdempotencyKey = "rollback_test_key"
        });
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(orderRes));
        Assert.Equal(0, await db.HospitalPaymentOrders.AsNoTracking().CountAsync(o => o.BillingId == bill.Id));
        Assert.DoesNotContain(db.ChangeTracker.Entries(), e => e.State != EntityState.Unchanged);

        var billCtrl = TestCmsFixture.CreateBillingController(scope.ServiceProvider, user);
        var cashRes = await billCtrl.UpdatePayment(bill.Id, new PatientPortalPaymentDto
        {
            PaymentMode = "Cash",
            Amount = 100m,
            ReferenceNumber = "Cash counter"
        });
        Assert.Equal(409, TestCmsFixture.StatusCodeOf(cashRes));
        Assert.Equal(0, await db.BillingPaymentTransactions.AsNoTracking().CountAsync(t => t.BillingId == bill.Id));
        Assert.DoesNotContain(db.ChangeTracker.Entries(), e => e.State != EntityState.Unchanged);
    }

    private static string ReadLocalOrderId(JsonElement el) =>
        el.TryGetProperty("localOrderId", out var camel) ? camel.GetString()!
        : el.GetProperty("LocalOrderId").GetString()!;

    private static CashfreeMerchantCredential SeedDistinctHospitalMerchantOnly(
        AppDbContext db,
        TestCmsFixture fixture,
        int hospitalId,
        string hospitalAppId,
        string hospitalSecret,
        string cmsOwnerAppId = "CF_CMS_OWNER_SEPARATE",
        string cmsOwnerSecret = "cfsk_cms_owner_separate_secret_000")
    {
        db.CmsOwnerMerchantSettings.Add(new CmsOwnerMerchantSetting
        {
            Provider = CmsOwnerMerchantSetting.ProviderCashfree,
            MerchantName = "CMS Owner",
            Mode = "Live",
            IsEnabled = true,
            IsCredentialVerified = true,
            KycStatus = CmsOwnerMerchantSetting.KycApproved
        });
        db.CashfreeMerchantCredentials.Add(new CashfreeMerchantCredential
        {
            Provider = CashfreeMerchantCredential.ProviderCashfree,
            MerchantType = CashfreeMerchantCredential.MerchantTypeCms,
            HospitalId = null,
            Mode = "Live",
            EncryptedAppId = fixture.CredentialStore.Encrypt(cmsOwnerAppId),
            EncryptedSecretKey = fixture.CredentialStore.Encrypt(cmsOwnerSecret),
            Version = 1,
            IsActive = true,
            IsVerified = true,
            CreatedAt = DateTime.UtcNow
        });
        db.HospitalMerchantSettings.Add(new HospitalMerchantSetting
        {
            HospitalId = hospitalId,
            Provider = HospitalMerchantSetting.ProviderCashfree,
            MerchantName = $"Hospital {hospitalId}",
            Mode = "Live",
            IsEnabled = true,
            IsCredentialVerified = true,
            KycStatus = HospitalMerchantSetting.KycApproved
        });
        var hospCred = new CashfreeMerchantCredential
        {
            Provider = CashfreeMerchantCredential.ProviderCashfree,
            MerchantType = CashfreeMerchantCredential.MerchantTypeHospital,
            HospitalId = hospitalId,
            Mode = "Live",
            EncryptedAppId = fixture.CredentialStore.Encrypt(hospitalAppId),
            EncryptedSecretKey = fixture.CredentialStore.Encrypt(hospitalSecret),
            Version = 1,
            IsActive = true,
            IsVerified = true,
            CreatedAt = DateTime.UtcNow
        };
        db.CashfreeMerchantCredentials.Add(hospCred);
        db.SaveChanges();
        return hospCred;
    }

    [Theory]
    [InlineData("OP")]
    [InlineData("Lab")]
    [InlineData("Pharmacy")]
    public async Task HospitalQrGeneration_UsesHospitalCredentials_OmitsS2SOrderPay_AndSupportsPartialAndFullPayments(string billingType)
    {
        const string hospAppId = "CF_HOSP_QR_PROD_99";
        const string hospSecret = "cfsk_hosp_qr_secret_999111";
        const decimal totalAmount = 250m;
        const decimal partialAmount = 100m;
        const decimal remainingAmount = 150m;

        var orderStatusById = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var orderAmountById = new System.Collections.Concurrent.ConcurrentDictionary<string, decimal>(StringComparer.Ordinal);
        var paymentByOrderId = new System.Collections.Concurrent.ConcurrentDictionary<string, (string PaymentId, decimal Amount, string Status)>(StringComparer.Ordinal);
        var createOrderCalls = 0;

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            var host = req.RequestUri?.Host ?? "";
            Assert.Equal("api.cashfree.com", host);

            // Hospital QR flow uses Cashfree Elements SDK client-side; backend must NEVER call S2S /orders/sessions.
            Assert.False(path.EndsWith("/orders/sessions", StringComparison.OrdinalIgnoreCase), "Unsupported S2S /orders/sessions endpoint must not be called.");

            // All backend gateway calls must carry the hospital's own credentials, never CMS Owner's.
            Assert.Equal(hospAppId, req.Headers.GetValues("x-client-id").Single());
            Assert.Equal(hospSecret, req.Headers.GetValues("x-client-secret").Single());

            if (req.Method == HttpMethod.Post && path.EndsWith("/orders", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref createOrderCalls);
                var reqJson = JsonDocument.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement;
                var orderId = reqJson.GetProperty("order_id").GetString()!;
                var amt = reqJson.GetProperty("order_amount").GetDecimal();
                orderStatusById[orderId] = "ACTIVE";
                orderAmountById[orderId] = amt;
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderId}",
                    order_id = orderId,
                    order_amount = amt,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(30).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                    payment_session_id = $"session_elem_{orderId}"
                });
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/payments", StringComparison.OrdinalIgnoreCase))
            {
                var orderId = path.Split('/', StringSplitOptions.RemoveEmptyEntries)[^2];
                if (!paymentByOrderId.TryGetValue(orderId, out var pay))
                    return StubHttpMessageHandler.Json(Array.Empty<object>());
                return StubHttpMessageHandler.Json(new[]
                {
                    new { cf_payment_id = pay.PaymentId, order_id = orderId, payment_amount = pay.Amount, payment_currency = "INR", payment_status = pay.Status }
                });
            }

            if (req.Method == HttpMethod.Get && path.Contains("/payments/", StringComparison.OrdinalIgnoreCase))
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var orderId = segments[^3];
                var pay = paymentByOrderId[orderId];
                return StubHttpMessageHandler.Json(new
                {
                    cf_payment_id = pay.PaymentId,
                    order_id = orderId,
                    payment_amount = pay.Amount,
                    payment_currency = "INR",
                    payment_status = pay.Status
                });
            }

            if (req.Method == HttpMethod.Get && path.Contains("/orders/", StringComparison.OrdinalIgnoreCase))
            {
                var orderId = path.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];
                var status = orderStatusById[orderId];
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderId}",
                    order_id = orderId,
                    order_amount = orderAmountById[orderId],
                    order_currency = "INR",
                    order_status = status,
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(30).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                    payment_session_id = $"session_elem_{orderId}"
                });
            }

            return StubHttpMessageHandler.Json(new { }, System.Net.HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, branch, _, _, _, bill) = fixture.SeedHospitalInvoice(db, suffix: $"QR-{billingType}", amount: totalAmount, billingType: billingType);
        SeedDistinctHospitalMerchantOnly(db, fixture, hosp.Id, hospAppId, hospSecret);

        var role = billingType == "Pharmacy" ? "Pharmacist" : "Receptionist";
        var user = TestCmsFixture.MakeUser(710, role, hosp.Id, branch.Id);
        var qrCtrl = TestCmsFixture.CreateHospitalPaymentQrsController(scope.ServiceProvider, user);
        var payCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider, user);
        var gateway = scope.ServiceProvider.GetRequiredService<HospitalCashfreeGatewayService>();
        var allocator = scope.ServiceProvider.GetRequiredService<HospitalPaymentAllocationService>();
        var recLogger = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HospitalPaymentQrsController>>();

        // 1. Partial QR ₹100 (works without S2S or desktop device metadata).
        var res1 = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = partialAmount,
            IdempotencyKey = $"qr_partial_{billingType}_1"
        }, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res1));
        var json1 = TestCmsFixture.JsonBodyOf(res1);
        var localOrderId1 = ReadLocalOrderId(json1);
        Assert.Equal("Pending", json1.GetProperty("status").GetString());
        Assert.Equal("ElementsSDK", json1.GetProperty("integrationType").GetString());
        Assert.Equal("upiQr", json1.GetProperty("qrComponent").GetString());
        Assert.Equal($"session_elem_{localOrderId1}", json1.GetProperty("paymentSessionId").GetString());
        Assert.Equal("Live", json1.GetProperty("mode").GetString());
        Assert.False(json1.GetProperty("isSandbox").GetBoolean());
        Assert.False(json1.GetProperty("reused").GetBoolean());
        Assert.Equal(1, createOrderCalls);

        // Idempotent replay with same key or repeated click reuses the active Elements SDK session without calling /orders again.
        var replayRes = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = partialAmount,
            IdempotencyKey = $"qr_partial_{billingType}_1"
        }, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(replayRes));
        var replayJson = TestCmsFixture.JsonBodyOf(replayRes);
        Assert.Equal(localOrderId1, ReadLocalOrderId(replayJson));
        Assert.Equal($"session_elem_{localOrderId1}", replayJson.GetProperty("paymentSessionId").GetString());
        Assert.True(replayJson.GetProperty("reused").GetBoolean());
        Assert.Equal(1, createOrderCalls);

        // Billing orders view exposes canResumeQr + paymentSessionId for pending Elements QR orders.
        var billingOrdersRes = await payCtrl.GetBillingOrders(bill.Id, CancellationToken.None);
        var firstOrderSummary = TestCmsFixture.JsonBodyOf(billingOrdersRes).GetProperty("orders").EnumerateArray().Single();
        Assert.True(firstOrderSummary.GetProperty("canResumeQr").GetBoolean());
        Assert.Equal($"session_elem_{localOrderId1}", firstOrderSummary.GetProperty("paymentSessionId").GetString());

        // Check status while no payment attempt exists returns 200 (never 409/502) and keeps Pending order active.
        var waitRes1 = await qrCtrl.ReconcileQrOrder(localOrderId1, gateway, allocator, recLogger, waitForPayment: false, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(waitRes1));
        Assert.False(TestCmsFixture.JsonBodyOf(waitRes1).GetProperty("paymentConfirmed").GetBoolean());

        // Customer scans Cashfree Elements QR and pays ₹100.
        paymentByOrderId[localOrderId1] = ($"cf_pay_{billingType}_1", partialAmount, "SUCCESS");
        orderStatusById[localOrderId1] = "PAID";

        var recPaid1 = await qrCtrl.ReconcileQrOrder(localOrderId1, gateway, allocator, recLogger, waitForPayment: true, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recPaid1));
        Assert.True(TestCmsFixture.JsonBodyOf(recPaid1).GetProperty("paymentConfirmed").GetBoolean());
        Assert.Equal("PartiallyPaid", (await db.Billings.AsNoTracking().SingleAsync(b => b.Id == bill.Id)).Status);

        // 2. Remaining QR ₹150.
        var res2 = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = remainingAmount,
            IdempotencyKey = $"qr_rem_{billingType}_2",
            DesktopBrowser = "chrome",
            DesktopOs = "windows"
        }, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(res2));
        var localOrderId2 = ReadLocalOrderId(TestCmsFixture.JsonBodyOf(res2));

        paymentByOrderId[localOrderId2] = ($"cf_pay_{billingType}_2", remainingAmount, "SUCCESS");
        orderStatusById[localOrderId2] = "PAID";

        var recPaid2 = await qrCtrl.ReconcileQrOrder(localOrderId2, gateway, allocator, recLogger, waitForPayment: true, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recPaid2));
        Assert.Equal("Paid", (await db.Billings.AsNoTracking().SingleAsync(b => b.Id == bill.Id)).Status);
        Assert.Equal(2, await db.HospitalPaymentTransactions.AsNoTracking().CountAsync(t => t.BillingId == bill.Id && t.Status == "Captured"));
        Assert.Equal(250m, await db.BillingPaymentTransactions.AsNoTracking().Where(t => t.BillingId == bill.Id && t.Status == "Paid").SumAsync(t => t.Amount));
    }

    [Fact]
    public async Task HospitalQrGeneration_GatewayRejectionOnOrderCreate_ReturnsSafeErrorWithoutSecrets_AndAllowsReconcileAndCancel()
    {
        const string hospAppId = "CF_HOSP_REJ_01";
        const string hospSecret = "cfsk_hosp_rej_secret_123456";

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (req.Method == HttpMethod.Post && path.EndsWith("/orders", StringComparison.OrdinalIgnoreCase))
            {
                return StubHttpMessageHandler.Json(new
                {
                    code = "order_create_forbidden",
                    type = "authentication_error",
                    message = "Order creation rejected for merchant validation."
                }, System.Net.HttpStatusCode.Forbidden, new() { ["x-request-id"] = "cf_req_ord_403_xyz" });
            }
            if (req.Method == HttpMethod.Get && path.EndsWith("/payments", StringComparison.OrdinalIgnoreCase))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.Contains("/orders/", StringComparison.OrdinalIgnoreCase))
            {
                return StubHttpMessageHandler.Json(new
                {
                    code = "order_not_found",
                    message = "Order does not exist"
                }, System.Net.HttpStatusCode.NotFound);
            }
            return StubHttpMessageHandler.Json(new { }, System.Net.HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, branch, _, _, _, bill) = fixture.SeedHospitalInvoice(db, suffix: "REJ41", amount: 5m, billingType: "Lab");
        SeedDistinctHospitalMerchantOnly(db, fixture, hosp.Id, hospAppId, hospSecret);

        var user = TestCmsFixture.MakeUser(720, "Receptionist", hosp.Id, branch.Id);
        var qrCtrl = TestCmsFixture.CreateHospitalPaymentQrsController(scope.ServiceProvider, user);
        var payCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider, user);
        var gateway = scope.ServiceProvider.GetRequiredService<HospitalCashfreeGatewayService>();
        var allocator = scope.ServiceProvider.GetRequiredService<HospitalPaymentAllocationService>();
        var recLogger = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HospitalPaymentQrsController>>();

        var res = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = 5m,
            IdempotencyKey = "9c851c43-dbff-476e-96b4-8547b873297a"
        }, CancellationToken.None);

        var statusCode = TestCmsFixture.StatusCodeOf(res);
        Assert.True(statusCode == 422 || statusCode == 502, $"Unexpected status code {statusCode}");
        var body = TestCmsFixture.JsonBodyOf(res);
        var localOrderId = ReadLocalOrderId(body);

        // Sanitized logs capture Cashfree details without leaking secrets or patient phone.
        var logs = fixture.DumpLogs();
        Assert.Contains("cf_req_ord_403_xyz", logs);
        Assert.DoesNotContain(hospSecret, logs);
        Assert.DoesNotContain(hospAppId, logs);
        Assert.DoesNotContain("9998887776", logs);

        // Refresh / Reconcile succeeds cleanly with HTTP 200 and detects NOT_FOUND.
        var recRes = await qrCtrl.ReconcileQrOrder(localOrderId, gateway, allocator, recLogger, waitForPayment: false, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recRes));
        Assert.False(TestCmsFixture.JsonBodyOf(recRes).GetProperty("paymentConfirmed").GetBoolean());
        Assert.True(TestCmsFixture.JsonBodyOf(recRes).GetProperty("canCancelOrder").GetBoolean());

        // Cancel unpaid request releases full ₹5 available balance.
        var cancelRes = await payCtrl.CancelOrder(localOrderId, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(cancelRes));
        Assert.True(TestCmsFixture.JsonBodyOf(cancelRes).GetProperty("reservationReleased").GetBoolean());
        var ordersRes = await payCtrl.GetBillingOrders(bill.Id, CancellationToken.None);
        Assert.Equal(5m, TestCmsFixture.JsonBodyOf(ordersRes).GetProperty("availableAmount").GetDecimal());
    }

    [Fact]
    public async Task HospitalQrGeneration_Gateway502AndLegacyQrInitiating_RecoversViaReconcileQrOrder()
    {
        var remoteOrderExists = false;
        var remoteStatus = "ACTIVE";
        var failOrderCreate = true;

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            Assert.False(path.EndsWith("/orders/sessions", StringComparison.OrdinalIgnoreCase));

            if (req.Method == HttpMethod.Post && path.EndsWith("/orders", StringComparison.OrdinalIgnoreCase))
            {
                if (failOrderCreate)
                    return StubHttpMessageHandler.Json(new { message = "Gateway temporarily unavailable" }, System.Net.HttpStatusCode.BadGateway, new() { ["x-request-id"] = "cf_req_502_ord" });

                var orderId = JsonDocument.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("order_id").GetString()!;
                remoteOrderExists = true;
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderId}",
                    order_id = orderId,
                    order_amount = 5m,
                    order_currency = "INR",
                    order_status = remoteStatus,
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(30).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                    payment_session_id = $"session_rec_{orderId}"
                });
            }
            if (req.Method == HttpMethod.Patch && path.Contains("/orders/", StringComparison.OrdinalIgnoreCase))
            {
                remoteStatus = "TERMINATED";
                var orderId = path.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];
                return StubHttpMessageHandler.Json(new { cf_order_id = $"cf_{orderId}", order_id = orderId, order_status = remoteStatus });
            }
            if (req.Method == HttpMethod.Get && path.EndsWith("/payments", StringComparison.OrdinalIgnoreCase))
                return StubHttpMessageHandler.Json(Array.Empty<object>());
            if (req.Method == HttpMethod.Get && path.Contains("/orders/", StringComparison.OrdinalIgnoreCase))
            {
                if (!remoteOrderExists)
                    return StubHttpMessageHandler.Json(new { code = "order_not_found", message = "Order does not exist" }, System.Net.HttpStatusCode.NotFound);
                var orderId = path.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderId}",
                    order_id = orderId,
                    order_amount = 5m,
                    order_currency = "INR",
                    order_status = remoteStatus,
                    order_expiry_time = DateTimeOffset.UtcNow.AddMinutes(30).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                    payment_session_id = $"session_rec_{orderId}"
                });
            }
            return StubHttpMessageHandler.Json(new { }, System.Net.HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, branch, _, _, _, bill) = fixture.SeedHospitalInvoice(db, suffix: "REC502", amount: 5m, billingType: "Lab");
        SeedDistinctHospitalMerchantOnly(db, fixture, hosp.Id, "CF_HOSP_REC", "cfsk_hosp_rec_secret_123");

        var user = TestCmsFixture.MakeUser(730, "Receptionist", hosp.Id, branch.Id);
        var qrCtrl = TestCmsFixture.CreateHospitalPaymentQrsController(scope.ServiceProvider, user);
        var payCtrl = TestCmsFixture.CreateHospitalPaymentsController(scope.ServiceProvider, user);
        var gateway = scope.ServiceProvider.GetRequiredService<HospitalCashfreeGatewayService>();
        var allocator = scope.ServiceProvider.GetRequiredService<HospitalPaymentAllocationService>();
        var recLogger = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HospitalPaymentQrsController>>();

        // Case A: Upstream 502 during order creation leaves Status="Creating"; Reconcile detects 404 NOT_FOUND -> marks "Failed" with 200 OK; Cancel releases balance.
        var resCreating502 = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = 5m,
            IdempotencyKey = "rec_502_creating_key"
        }, CancellationToken.None);
        Assert.Equal(502, TestCmsFixture.StatusCodeOf(resCreating502));
        var creatingId = ReadLocalOrderId(TestCmsFixture.JsonBodyOf(resCreating502));
        Assert.Equal("Creating", (await db.HospitalPaymentOrders.AsNoTracking().SingleAsync(o => o.LocalOrderId == creatingId)).Status);

        var recCreating = await qrCtrl.ReconcileQrOrder(creatingId, gateway, allocator, recLogger, waitForPayment: false, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recCreating));
        Assert.Equal("Failed", TestCmsFixture.JsonBodyOf(recCreating).GetProperty("status").GetString());
        Assert.Equal("NOT_FOUND", TestCmsFixture.JsonBodyOf(recCreating).GetProperty("gatewayOrderStatus").GetString());
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(await payCtrl.CancelOrder(creatingId, CancellationToken.None)));

        // Case B: Simulate a stuck legacy "QrInitiating" DB order from pre-Elements S2S flow; Reconcile recovers to "Failed" (200 OK) and retry activates Elements SDK session cleanly on the same order.
        failOrderCreate = false;
        var resOk = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = 5m,
            IdempotencyKey = "rec_legacy_qr_init_key"
        }, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(resOk));
        var qrInitId = ReadLocalOrderId(TestCmsFixture.JsonBodyOf(resOk));

        var dbOrder = await db.HospitalPaymentOrders.SingleAsync(o => o.LocalOrderId == qrInitId);
        dbOrder.Status = "QrInitiating";
        await db.SaveChangesAsync();

        var recSession = await qrCtrl.ReconcileQrOrder(qrInitId, gateway, allocator, recLogger, waitForPayment: false, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recSession));
        Assert.Equal("Failed", TestCmsFixture.JsonBodyOf(recSession).GetProperty("status").GetString());
        Assert.Equal("Failed", (await db.HospitalPaymentOrders.AsNoTracking().SingleAsync(o => o.LocalOrderId == qrInitId)).Status);

        // Retrying Create reuses the same active Cashfree order, transitions it back to Pending for Elements SDK.
        var resRetryOk = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = 5m,
            IdempotencyKey = "rec_legacy_qr_retry_key"
        }, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(resRetryOk));
        var retryJson = TestCmsFixture.JsonBodyOf(resRetryOk);
        Assert.Equal(qrInitId, ReadLocalOrderId(retryJson));
        Assert.Equal("Pending", retryJson.GetProperty("status").GetString());
        Assert.Equal("ElementsSDK", retryJson.GetProperty("integrationType").GetString());
        Assert.Equal("upiQr", retryJson.GetProperty("qrComponent").GetString());
        Assert.Equal($"session_rec_{qrInitId}", retryJson.GetProperty("paymentSessionId").GetString());
    }

    [Fact]
    public async Task HospitalQrGeneration_AbandonedUserDroppedAndPendingAndConcurrentClicks_PreventDuplicateCharges()
    {
        var orderExpiry = DateTimeOffset.UtcNow.AddMinutes(30);
        var attempts = new System.Collections.Generic.List<(string PaymentId, decimal Amount, string Status)>();

        using var fixture = new TestCmsFixture("Live", httpResponder: req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            Assert.False(path.EndsWith("/orders/sessions", StringComparison.OrdinalIgnoreCase));

            if (req.Method == HttpMethod.Post && path.EndsWith("/orders", StringComparison.OrdinalIgnoreCase))
            {
                var orderId = JsonDocument.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("order_id").GetString()!;
                return StubHttpMessageHandler.Json(new
                {
                    cf_order_id = $"cf_{orderId}",
                    order_id = orderId,
                    order_amount = 120m,
                    order_currency = "INR",
                    order_status = "ACTIVE",
                    order_expiry_time = orderExpiry.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                    payment_session_id = $"session_drop_{orderId}"
                });
            }
            if (req.Method == HttpMethod.Get && path.EndsWith("/payments", StringComparison.OrdinalIgnoreCase))
            {
                var orderId = path.Split('/', StringSplitOptions.RemoveEmptyEntries)[^2];
                lock (attempts)
                {
                    return StubHttpMessageHandler.Json(attempts.Select(a => new
                    {
                        cf_payment_id = a.PaymentId,
                        order_id = orderId,
                        payment_amount = a.Amount,
                        payment_currency = "INR",
                        payment_status = a.Status
                    }).ToArray());
                }
            }
            if (req.Method == HttpMethod.Get && path.Contains("/payments/", StringComparison.OrdinalIgnoreCase))
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var orderId = segments[^3];
                var payId = segments[^1];
                lock (attempts)
                {
                    var match = attempts.Single(a => a.PaymentId == payId);
                    return StubHttpMessageHandler.Json(new
                    {
                        cf_payment_id = match.PaymentId,
                        order_id = orderId,
                        payment_amount = match.Amount,
                        payment_currency = "INR",
                        payment_status = match.Status
                    });
                }
            }
            if (req.Method == HttpMethod.Get && path.Contains("/orders/", StringComparison.OrdinalIgnoreCase))
            {
                var orderId = path.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];
                lock (attempts)
                {
                    var paid = attempts.Any(a => a.Status == "SUCCESS");
                    return StubHttpMessageHandler.Json(new
                    {
                        cf_order_id = $"cf_{orderId}",
                        order_id = orderId,
                        order_amount = 120m,
                        order_currency = "INR",
                        order_status = paid ? "PAID" : "ACTIVE",
                        order_expiry_time = orderExpiry.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                        payment_session_id = $"session_drop_{orderId}"
                    });
                }
            }
            return StubHttpMessageHandler.Json(new { }, System.Net.HttpStatusCode.NotFound);
        });

        using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (hosp, branch, _, _, _, bill) = fixture.SeedHospitalInvoice(db, suffix: "DROP", amount: 120m, billingType: "OP");
        SeedDistinctHospitalMerchantOnly(db, fixture, hosp.Id, "CF_HOSP_DROP", "cfsk_hosp_drop_secret_123");

        var user = TestCmsFixture.MakeUser(740, "Receptionist", hosp.Id, branch.Id);
        var qrCtrl = TestCmsFixture.CreateHospitalPaymentQrsController(scope.ServiceProvider, user);
        var gateway = scope.ServiceProvider.GetRequiredService<HospitalCashfreeGatewayService>();
        var allocator = scope.ServiceProvider.GetRequiredService<HospitalPaymentAllocationService>();
        var recLogger = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HospitalPaymentQrsController>>();

        // 1. Concurrent clicks: only 1 active Elements QR order reserved (never 2 DB orders).
        using var scope2 = fixture.CreateScope();
        var qrCtrl2 = TestCmsFixture.CreateHospitalPaymentQrsController(scope2.ServiceProvider, user);
        var tasks = new[]
        {
            qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest { BillingId = bill.Id, Amount = 120m, IdempotencyKey = "conc_qr_a" }, CancellationToken.None),
            qrCtrl2.Create(new HospitalPaymentQrsController.CreateQrRequest { BillingId = bill.Id, Amount = 120m, IdempotencyKey = "conc_qr_b" }, CancellationToken.None)
        };
        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, await db.HospitalPaymentOrders.AsNoTracking().CountAsync(o => o.BillingId == bill.Id));
        var okResult = results.First(r => TestCmsFixture.StatusCodeOf(r) == 200);
        var localOrderId = ReadLocalOrderId(TestCmsFixture.JsonBodyOf(okResult));

        // 2. Customer drops QR #1 -> Reconcile detects USER_DROPPED -> order moves to Failed cleanly.
        lock (attempts) { attempts.Add(("cf_qr_attempt_1", 120m, "USER_DROPPED")); }
        var recDrop = await qrCtrl.ReconcileQrOrder(localOrderId, gateway, allocator, recLogger, waitForPayment: true, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recDrop));
        Assert.True(TestCmsFixture.JsonBodyOf(recDrop).GetProperty("qrAttemptExpired").GetBoolean());
        Assert.Equal("Failed", TestCmsFixture.JsonBodyOf(recDrop).GetProperty("status").GetString());

        // 3. Retry QR re-activates the same Cashfree order cleanly to Pending for Elements SDK.
        orderExpiry = DateTimeOffset.UtcNow.AddMinutes(3);
        var retryRes = await qrCtrl.Create(new HospitalPaymentQrsController.CreateQrRequest
        {
            BillingId = bill.Id,
            Amount = 120m,
            IdempotencyKey = "retry_after_drop_key"
        }, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(retryRes));
        Assert.Equal(localOrderId, ReadLocalOrderId(TestCmsFixture.JsonBodyOf(retryRes)));
        Assert.Equal("Pending", TestCmsFixture.JsonBodyOf(retryRes).GetProperty("status").GetString());
        Assert.Equal(1, await db.HospitalPaymentOrders.AsNoTracking().CountAsync(o => o.BillingId == bill.Id));

        // Customer pays QR #2 -> Bill marked Paid once.
        lock (attempts) { attempts.Add(("cf_qr_attempt_2", 120m, "SUCCESS")); }
        var recPaid = await qrCtrl.ReconcileQrOrder(localOrderId, gateway, allocator, recLogger, waitForPayment: true, CancellationToken.None);
        Assert.Equal(200, TestCmsFixture.StatusCodeOf(recPaid));
        Assert.True(TestCmsFixture.JsonBodyOf(recPaid).GetProperty("paymentConfirmed").GetBoolean());
        Assert.Equal("Paid", (await db.Billings.AsNoTracking().SingleAsync(b => b.Id == bill.Id)).Status);
        Assert.Equal(1, await db.HospitalPaymentTransactions.AsNoTracking().CountAsync(t => t.BillingId == bill.Id && t.Status == "Captured"));
    }
}
