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
}
