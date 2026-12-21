using System;
using System.Security.Claims;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Authorization;
using AuthDemo.Data;
using AuthDemo.Models;
using AuthDemo.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Controllers;

// =====================================================
// CASHFREE - HOSPITAL DYNAMIC UPI QR PAYMENTS
//
// Supports:
// 1. Amount-based dynamic QR generation.
// 2. Full and partial invoice payments.
// 3. Hospital-specific merchant credentials.
// 4. Branch merchant inheritance.
// 5. Stable idempotency keys.
// 6. Existing payment order reservations.
// 7. Historical QR records.
//
// QR generation does not confirm a payment.
// Payment allocation requires independent verification.
// =====================================================

[ApiController]
[Route("api/hospital-payments/qrs")]
[Authorize(Roles = "Receptionist,Admin,Pharmacist")]
[RequirePermission("Billing")]
public sealed class HospitalPaymentQrsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PaymentMerchantRouter _router;
    private readonly HospitalPaymentOrderService _orders;

    public HospitalPaymentQrsController(
        AppDbContext db,
        PaymentMerchantRouter router,
        HospitalPaymentOrderService orders)
    {
        _db = db;
        _router = router;
        _orders = orders;
    }

    // =====================================================
    // REQUEST MODEL
    // =====================================================

    public sealed class CreateQrRequest
    {
        public int BillingId { get; set; }

        public decimal Amount { get; set; }

        public string? IdempotencyKey { get; set; }

        public string? DesktopBrowser { get; set; }

        public string? DesktopOs { get; set; }
    }

    // =====================================================
    // AUTHENTICATED HOSPITAL AND BRANCH
    // =====================================================

    private int HospitalId =>
        int.TryParse(
            User.FindFirstValue("HospitalId"),
            out var id)
            ? id : 0;

    private int? BranchId =>
        int.TryParse(
            User.FindFirstValue("BranchId"),
            out var id)
            ? id : null;

    // =====================================================
    // BILLING ACCESS VALIDATION
    // =====================================================

    private bool CanAccess(Billing bill) =>
        bill.HospitalId == HospitalId &&

        (
            User.IsInRole("Admin") ||

            (
                BranchId.HasValue &&
                BranchId.Value > 0 &&
                BranchId == bill.BranchId
            )
        ) &&

        (
            !User.IsInRole("Pharmacist") ||

            string.Equals(
                bill.BillingType,
                "Pharmacy",
                StringComparison.OrdinalIgnoreCase)
        );

    // =====================================================
    // POST - GENERATE DYNAMIC CASHFREE QR
    //
    // POST /api/hospital-payments/qrs
    //
    // Creates an amount-specific Cashfree payment order
    // and requests a dynamic UPI QR.
    //
    // The order service owns:
    // - Invoice balance reservation.
    // - Merchant credential pinning.
    // - Gateway order creation.
    // - QR initiation.
    // - Duplicate payment protection.
    // =====================================================

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateQrRequest request,
        CancellationToken ct)
    {
        // Payment session and QR responses must not
        // be stored in intermediary HTTP caches.

        Response.Headers["Cache-Control"] = "no-store";

        // =================================================
        // VALIDATE HOSPITAL
        // =================================================

        if (HospitalId <= 0)
            return Forbid();

        // =================================================
        // VALIDATE PAYMENT REQUEST
        // =================================================

        if (request == null ||
            request.BillingId <= 0 ||
            request.Amount <= 0m ||
            decimal.Round(request.Amount, 2) !=
                request.Amount)
        {
            return BadRequest(new
            {
                message =
                    "Provide a valid invoice and positive " +
                    "amount with at most two decimals."
            });
        }

        // =================================================
        // VALIDATE IDEMPOTENCY HEADER
        // =================================================

        var header =
            Request.Headers["Idempotency-Key"];

        if (header.Count > 1)
        {
            return BadRequest(new
            {
                message =
                    "Only one Idempotency-Key is allowed."
            });
        }

        var headerKey = header.ToString();

        if (!string.IsNullOrEmpty(headerKey) &&
            !string.IsNullOrEmpty(
                request.IdempotencyKey) &&

            !string.Equals(
                headerKey,
                request.IdempotencyKey,
                StringComparison.Ordinal))
        {
            return BadRequest(new
            {
                message =
                    "Conflicting idempotency keys."
            });
        }

        var key = string.IsNullOrEmpty(headerKey)
            ? request.IdempotencyKey
            : headerKey;

        if (string.IsNullOrWhiteSpace(key) ||
            key.Length > 100 ||
            key != key.Trim())
        {
            return BadRequest(new
            {
                message =
                    "A stable Idempotency-Key of at most " +
                    "100 characters is required. Reuse it " +
                    "when retrying the same payment."
            });
        }

        foreach (var character in key)
        {
            var valid =
                (character >= 'a' && character <= 'z') ||
                (character >= 'A' && character <= 'Z') ||
                (character >= '0' && character <= '9') ||
                character == '-' ||
                character == '_';

            if (!valid)
            {
                return BadRequest(new
                {
                    message =
                        "IdempotencyKey may contain only " +
                        "letters, numbers, hyphens and underscores."
                });
            }
        }

        // =================================================
        // OPTIONAL CLIENT ENVIRONMENT METADATA
        //
        // Dynamic UPI QR is rendered via Cashfree Elements
        // SDK (upiQr), so desktop browser/OS metadata is optional.
        // =================================================

        var desktopBrowser =
            request.DesktopBrowser?.Trim();

        var desktopOs =
            request.DesktopOs?.Trim();

        if ((!string.IsNullOrWhiteSpace(desktopBrowser) && desktopBrowser.Length > 100) ||
            (!string.IsNullOrWhiteSpace(desktopOs) && desktopOs.Length > 100))
        {
            return BadRequest(new
            {
                message =
                    "Desktop browser and OS metadata cannot exceed 100 characters."
            });
        }

        // =================================================
        // LOAD HOSPITAL INVOICE
        // =================================================

        var bill = await _db.Billings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == request.BillingId &&
                    x.HospitalId == HospitalId,
                ct);

        if (bill == null)
        {
            return NotFound(new
            {
                message = "Invoice not found."
            });
        }

        // =================================================
        // VALIDATE BRANCH AND ROLE ACCESS
        // =================================================

        if (!CanAccess(bill))
            return Forbid();

        // =================================================
        // VALIDATE INVOICE AMOUNT
        // =================================================

        if (bill.TotalAmount <= 0m ||
            decimal.Round(bill.TotalAmount, 2) !=
                bill.TotalAmount)
        {
            return Conflict(new
            {
                message =
                    "Invoice has an invalid total amount."
            });
        }

        if (request.Amount > bill.TotalAmount)
        {
            return BadRequest(new
            {
                message =
                    "Payment amount cannot exceed " +
                    "the invoice total.",

                invoiceAmount = bill.TotalAmount
            });
        }

        // =================================================
        // PREVENT NEW PAYMENTS FOR CANCELLED INVOICES
        // =================================================

        if (string.Equals(
                bill.Status,
                "Cancelled",
                StringComparison.OrdinalIgnoreCase) ||

            string.Equals(
                bill.Status,
                "Canceled",
                StringComparison.OrdinalIgnoreCase) ||

            string.Equals(
                bill.Status,
                "Voided",
                StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new
            {
                message =
                    "Payments are not allowed for " +
                    "cancelled or voided invoices."
            });
        }

        // =================================================
        // VALIDATE HOSPITAL CASHFREE MERCHANT
        //
        // Branches inherit the parent hospital's merchant.
        // The order service independently validates and
        // pins the merchant before contacting Cashfree.
        // =================================================

        if (bill.BranchId is null or <= 0)
        {
            return Conflict(new
            {
                message = "A valid billing branch is required."
            });
        }

        try
        {
            await _router.GetBranchBillingMerchantAsync(
                HospitalId,
                bill.BranchId.Value,
                ct);
        }
        catch (InvalidOperationException)
        {
            return Conflict(new
            {
                message =
                    "A verified Cashfree merchant is " +
                    "required for this hospital and branch."
            });
        }

        ct.ThrowIfCancellationRequested();

        // =================================================
        // GENERATE AMOUNT-BASED DYNAMIC CASHFREE QR
        //
        // IMPORTANT:
        //
        // Do not call the normal CreateAsync method here.
        //
        // CreateDynamicQrAsync creates the Cashfree order
        // and requests the actual UPI QR through the
        // Cashfree gateway service.
        //
        // Do not create a second HospitalPaymentQr record.
        // Do not reserve the invoice amount twice.
        // Do not mark the invoice as paid here.
        //
        // The generated order remains the authoritative
        // payment and reconciliation reference.
        // =================================================

        return await _orders.CreateDynamicQrAsync(
            HospitalId,
            bill,
            request.Amount,
            key,
            desktopBrowser,
            desktopOs,
            ct);
    }

    // =====================================================
    // GET - CHECK NEW CASHFREE QR ORDER STATUS
    //
    // GET /api/hospital-payments/qrs/orders/{localOrderId}
    //
    // Returns local payment state only.
    // Gateway reconciliation and payment allocation
    // are performed by the existing verified payment flow.
    // =====================================================

    [HttpGet("orders/{localOrderId}")]
    public async Task<IActionResult> GetOrderStatus(
        string localOrderId,
        CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";

        if (HospitalId <= 0)
            return Forbid();

        if (string.IsNullOrWhiteSpace(localOrderId) ||
            !Guid.TryParseExact(
                localOrderId,
                "N",
                out _))
        {
            return BadRequest(new
            {
                message =
                    "Invalid local payment order ID."
            });
        }

        // =================================================
        // LOAD CASHFREE PAYMENT ORDER
        // =================================================

        var order = await _db.HospitalPaymentOrders
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.HospitalId == HospitalId &&
                    x.LocalOrderId == localOrderId,
                ct);

        if (order == null)
        {
            return NotFound(new
            {
                message =
                    "Payment order not found."
            });
        }

        // =================================================
        // VALIDATE ASSOCIATED INVOICE
        // =================================================

        var bill = await _db.Billings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == order.BillingId &&
                    x.HospitalId == HospitalId,
                ct);

        if (bill == null ||
            !CanAccess(bill) ||
            order.BranchId != bill.BranchId ||
            order.PatientId != bill.PatientId)
        {
            return Forbid();
        }

        // =================================================
        // VALIDATE CASHFREE PAYMENT IDENTITY
        // =================================================

        if (order.CashfreeCredentialId is null or <= 0 ||
            order.Mode is not ("Test" or "Live") ||
            order.Currency != "INR")
        {
            return Conflict(new
            {
                message =
                    "Payment order requires merchant " +
                    "or payment identity reconciliation."
            });
        }

        // =================================================
        // CHECK LOCAL PAYMENT EXPIRY
        //
        // Local expiry is informational.
        // It is not proof that Cashfree has closed
        // the payment or released the reservation.
        // =================================================

        var isExpired =
            order.ExpiresAt.HasValue &&
            order.ExpiresAt.Value <= DateTime.UtcNow;

        var isCaptured = order.Status == "Captured";

        // =================================================
        // CHECK COMPLETED FINANCIAL ALLOCATION
        // =================================================

        var matchingAllocations = 0;

        if (isCaptured && ValidGatewayId(order.GatewayPaymentId) &&
            ValidGatewayId(order.GatewayOrderId))
        {
            matchingAllocations =
                await _db.HospitalPaymentTransactions
                    .AsNoTracking()
                    .CountAsync(
                        x =>
                            x.HospitalId == HospitalId &&
                            x.BillingId == order.BillingId &&
                            x.HospitalPaymentOrderId ==
                                order.Id &&
                            x.HospitalPaymentQrId == null &&
                            x.PaymentSource == "Order" &&
                            x.GatewayPaymentId ==
                                order.GatewayPaymentId &&
                            x.GatewayOrderId ==
                                order.GatewayOrderId &&
                            x.Mode == order.Mode &&
                            x.Amount == order.Amount &&
                            x.Status == "Captured" &&

                            _db.BillingPaymentTransactions.Any(
                                ledger =>
                                    ledger.Id ==
                                        x.BillingPaymentTransactionId &&
                                    ledger.HospitalId ==
                                        HospitalId &&
                                    ledger.BranchId ==
                                        order.BranchId &&
                                    ledger.BillingId ==
                                        order.BillingId &&
                                    ledger.Amount ==
                                        order.Amount &&
                                    ledger.PaymentMethod ==
                                        "Cashfree" &&
                                    ledger.ReferenceNumber ==
                                        order.GatewayPaymentId &&
                                    ledger.Status == "Paid"),
                        ct);
        }

        var paymentConfirmed =
            isCaptured && matchingAllocations == 1 &&
            await _db.HospitalPaymentTransactions.AsNoTracking().CountAsync(
                x => x.Mode == order.Mode && x.GatewayPaymentId == order.GatewayPaymentId, ct) == 1 &&
            await _db.BillingPaymentTransactions.AsNoTracking().CountAsync(
                x => x.PaymentMethod == "Cashfree" && x.ReferenceNumber == order.GatewayPaymentId, ct) == 1;

        var requiresReview =
            order.Status == "ReviewRequired" ||
            (isCaptured && !paymentConfirmed);

        var displayStatus = requiresReview
            ? "ReviewRequired"
            : order.Status;

        // =================================================
        // RETURN LOCAL PAYMENT STATUS
        // =================================================

        return Ok(new
        {
            order.LocalOrderId,

            gatewayOrderId =
                order.GatewayOrderId,

            gatewayPaymentId =
                order.GatewayPaymentId,

            order.BillingId,

            order.Amount,

            order.Currency,

            status = displayStatus,

            order.Mode,

            expiresAt = order.ExpiresAt,

            isExpired,
            orderExpiresAtUtc = order.ExpiresAt,
            qrExpiryKnown = false,
            canRequestReplacementQr = false,
            reservationReleaseConfirmed = false,
            recoveryRequired = !paymentConfirmed && (isExpired || requiresReview),

            paymentConfirmed,

            requiresManualReview =
                requiresReview,

            paidAt = order.PaidAt,

            billingStatus = bill.Status,

            paymentMode = bill.PaymentMode,

            message = paymentConfirmed
                ? "Payment verified and allocated."

                : requiresReview
                    ? "Payment requires reconciliation."

                    : isExpired
                        ? "Local expiry reached. Check gateway " +
                          "status before requesting another QR."

                        : "Awaiting verified payment confirmation."
        });
    }

    private static bool ValidGatewayId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= 150 && id == id.Trim();

    private static string? ReadGatewayText(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() :
              value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null
            : null;

    // Recovery is explicit, never a side effect of GET or local expiry.
    // Expired orders can still have a successful payment. Never release a
    // reservation or generate a second QR based only on a local timestamp.
    [HttpPost("orders/{localOrderId}/reconcile")]
    public async Task<IActionResult> ReconcileQrOrder(
        string localOrderId,
        [FromServices] HospitalCashfreeGatewayService gateway,
        [FromServices] HospitalPaymentAllocationService allocator,
        [FromServices] ILogger<HospitalPaymentQrsController> logger,
        [FromQuery] bool waitForPayment = false,
        CancellationToken ct = default)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (HospitalId <= 0) return Forbid();
        if (!Guid.TryParseExact(localOrderId, "N", out _))
            return BadRequest(new { message = "Invalid local payment order ID." });

        var order = await _db.HospitalPaymentOrders.AsNoTracking().SingleOrDefaultAsync(
            x => x.HospitalId == HospitalId && x.LocalOrderId == localOrderId, ct);
        if (order == null) return NotFound();
        var bill = await _db.Billings.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == order.BillingId && x.HospitalId == HospitalId, ct);
        if (bill == null || !CanAccess(bill) || bill.BranchId != order.BranchId ||
            bill.PatientId != order.PatientId) return Forbid();
        if (order.CashfreeCredentialId is null or <= 0 || !ValidGatewayId(order.GatewayOrderId) ||
            order.Mode is not ("Test" or "Live") || order.Currency != "INR" ||
            order.Amount <= 0m || decimal.Round(order.Amount, 2) != order.Amount)
            return Conflict(new { status = "ReviewRequired", message = "Invalid original Cashfree order mapping." });
        if (await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == order.Id, ct))
            return Conflict(new { status = "ReviewRequired", message = "Use payment link reconciliation." });
        if (order.Status == "Captured") return await GetOrderStatus(localOrderId, ct);
        if (order.Status is not ("Creating" or "Pending" or "QrInitiating" or "QrIssued" or "Expired" or "Failed"))
            return Conflict(new { status = "ReviewRequired", message = "Order state is not eligible for QR recovery." });

        try
        {
            JsonElement remoteOrder;
            try
            {
                remoteOrder = await gateway.FetchOrderAsync(HospitalId, order.Mode,
                    order.GatewayOrderId!, order.CashfreeCredentialId.Value, ct);
            }
            catch (HospitalCashfreeGatewayService.CashfreeGatewayException cfEx) when (
                cfEx.HttpStatusCode == 404 &&
                order.Status is "Creating" or "Failed" &&
                string.IsNullOrWhiteSpace(order.GatewayPaymentId))
            {
                if (order.Status == "Creating")
                {
                    await _db.HospitalPaymentOrders
                        .Where(x => x.Id == order.Id && x.HospitalId == HospitalId &&
                            x.Status == "Creating" && x.GatewayPaymentId == null)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(x => x.Status, "Failed"), ct);
                }

                return Ok(new
                {
                    order.LocalOrderId,
                    order.BillingId,
                    status = "Failed",
                    gatewayOrderStatus = "NOT_FOUND",
                    gatewayPaymentStatus = (string?)null,
                    qrAttemptExpired = true,
                    awaitingPayment = false,
                    paymentConfirmed = false,
                    reservationReleaseConfirmed = false,
                    billingStatus = bill.Status,
                    canCancelOrder = true,
                    message = "Cashfree did not create this payment order. Cancel this unpaid request to release the balance or try generating a new QR."
                });
            }

            var remoteOrderStatus = ReadGatewayText(remoteOrder, "order_status");
            var effectiveStatus = order.Status;

            if (effectiveStatus == "Creating" &&
                remoteOrderStatus is "ACTIVE" or "PAID")
            {
                var recoveredSessionId = ReadGatewayText(remoteOrder, "payment_session_id");
                var recoveredCfOrderId = ReadGatewayText(remoteOrder, "cf_order_id");
                DateTime? recoveredExpiresAt = null;
                if (remoteOrder.TryGetProperty("order_expiry_time", out var expEl) &&
                    expEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(expEl.GetString(),
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var parsedExp))
                {
                    recoveredExpiresAt = parsedExp.UtcDateTime;
                }

                await _db.HospitalPaymentOrders
                    .Where(x => x.Id == order.Id && x.HospitalId == HospitalId && x.Status == "Creating")
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.PaymentSessionId, recoveredSessionId ?? order.PaymentSessionId)
                        .SetProperty(x => x.CfOrderId, recoveredCfOrderId ?? order.CfOrderId)
                        .SetProperty(x => x.ExpiresAt, recoveredExpiresAt ?? order.ExpiresAt)
                        .SetProperty(x => x.Status, "Pending"), ct);
                effectiveStatus = "Pending";
            }

            var attempts = await gateway.FetchOrderPaymentsAsync(HospitalId, order.Mode,
                order.GatewayOrderId!, order.CashfreeCredentialId.Value, ct);
            if (attempts.ValueKind != JsonValueKind.Array)
                return StatusCode(502, new { status = "ReviewRequired", message = "Invalid gateway response." });
            var attemptList = attempts.EnumerateArray().ToList();
            var successful = attemptList
                .Where(x => ReadGatewayText(x, "payment_status") == "SUCCESS").Take(2).ToList();
            if (successful.Count == 0)
            {
                var currentAttempt = !string.IsNullOrWhiteSpace(order.GatewayPaymentId)
                    ? attemptList.FirstOrDefault(x =>
                        ReadGatewayText(x, "cf_payment_id") == order.GatewayPaymentId)
                    : attemptList.LastOrDefault();
                var attemptStatus = currentAttempt.ValueKind == JsonValueKind.Object
                    ? ReadGatewayText(currentAttempt, "payment_status")
                    : null;
                var hasPendingAttempt = attemptList.Any(x =>
                    ReadGatewayText(x, "payment_status") is "PENDING" or "FLAGGED");
                var isRemoteExpired = string.Equals(remoteOrderStatus, "EXPIRED", StringComparison.OrdinalIgnoreCase);
                var isRemoteTerminated = string.Equals(remoteOrderStatus, "TERMINATED", StringComparison.OrdinalIgnoreCase);
                var isTerminalAttempt = !string.IsNullOrWhiteSpace(attemptStatus) &&
                    attemptStatus is "FAILED" or "USER_DROPPED" or "CANCELLED" or "VOID";
                var neverIssuedQr = effectiveStatus == "QrInitiating" &&
                    string.IsNullOrWhiteSpace(order.GatewayPaymentId) &&
                    attemptList.Count == 0;
                var qrAttemptExpired = !hasPendingAttempt &&
                    (isRemoteExpired || isRemoteTerminated || isTerminalAttempt || neverIssuedQr);

                if (!hasPendingAttempt)
                {
                    string? updatedLocalStatus = null;
                    if (isRemoteExpired && effectiveStatus is "Creating" or "Pending" or "QrInitiating" or "QrIssued")
                        updatedLocalStatus = "Expired";
                    else if ((isRemoteTerminated || isTerminalAttempt || neverIssuedQr) &&
                             effectiveStatus is "Creating" or "QrInitiating" or "QrIssued" or "Pending")
                        updatedLocalStatus = "Failed";

                    if (!string.IsNullOrWhiteSpace(updatedLocalStatus) && updatedLocalStatus != effectiveStatus)
                    {
                        await _db.HospitalPaymentOrders
                            .Where(x => x.Id == order.Id && x.HospitalId == HospitalId &&
                                x.Status == effectiveStatus && x.GatewayPaymentId == order.GatewayPaymentId)
                            .ExecuteUpdateAsync(setters => setters
                                .SetProperty(x => x.Status, updatedLocalStatus), ct);
                        effectiveStatus = updatedLocalStatus;
                    }
                }

                var statusMessage = hasPendingAttempt
                    ? "Cashfree payment is pending confirmation. Check payment status again shortly."
                    : neverIssuedQr
                        ? "The previous UPI QR session was not completed at Cashfree. Generate a new QR or cancel this unpaid request."
                        : qrAttemptExpired
                            ? "The UPI QR attempt expired or was not completed. Generate a new QR or cancel this unpaid request."
                            : waitForPayment
                                ? "Awaiting completed payment from Cashfree."
                                : "No completed payment verified yet. Generate a new QR or cancel the unpaid request to release the balance.";

                return Ok(new
                {
                    order.LocalOrderId,
                    order.BillingId,
                    status = effectiveStatus,
                    gatewayOrderStatus = remoteOrderStatus,
                    gatewayPaymentStatus = attemptStatus,
                    qrAttemptExpired,
                    awaitingPayment = !qrAttemptExpired,
                    paymentConfirmed = false,
                    reservationReleaseConfirmed = false,
                    billingStatus = bill.Status,
                    canCancelOrder = !hasPendingAttempt,
                    message = statusMessage
                });
            }
            if (successful.Count != 1)
                return Conflict(new { status = "ReviewRequired", message = "Multiple successful payment attempts." });
            var payment = successful[0];
            var paymentId = ReadGatewayText(payment, "cf_payment_id");
            if (!ValidGatewayId(paymentId) || ReadGatewayText(payment, "order_id") != order.GatewayOrderId ||
                (!string.IsNullOrEmpty(order.GatewayPaymentId) && order.GatewayPaymentId != paymentId) ||
                ReadGatewayText(payment, "payment_currency") != "INR" ||
                !payment.TryGetProperty("payment_amount", out var amount) || amount.ValueKind != JsonValueKind.Number ||
                !amount.TryGetDecimal(out var paid) || paid != order.Amount)
                return Conflict(new { status = "ReviewRequired", message = "Gateway payment identity or amount mismatch." });

            // The allocator independently verifies the gateway and owns ledger writes.
            await allocator.AllocateOrderAsync(HospitalId, order.Id, paymentId!, ct);
            _db.ChangeTracker.Clear();
            var current = await _db.HospitalPaymentOrders.AsNoTracking().SingleOrDefaultAsync(
                x => x.Id == order.Id && x.HospitalId == HospitalId, ct);
            if (current == null || current.Status != "Captured" || current.GatewayPaymentId != paymentId ||
                current.GatewayOrderId != order.GatewayOrderId || current.CashfreeCredentialId != order.CashfreeCredentialId ||
                current.Amount != order.Amount || current.Mode != order.Mode || current.BillingId != order.BillingId ||
                current.BranchId != order.BranchId || current.PatientId != order.PatientId)
                return Conflict(new { status = "ReviewRequired", paymentConfirmed = false, message = "Allocation could not be confirmed." });
            return await GetOrderStatus(localOrderId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HospitalCashfreeGatewayService.CashfreeGatewayException cfEx)
        {
            _db.ChangeTracker.Clear();
            logger.LogWarning(
                "QR recovery Cashfree error. HospitalId={HospitalId}, OrderId={OrderId}, HttpStatus={HttpStatus}, GatewayCode={GatewayCode}, GatewayMessage={GatewayMessage}, RequestId={RequestId}",
                HospitalId, order.Id, cfEx.HttpStatusCode, cfEx.GatewayCode, cfEx.GatewayMessage, cfEx.GatewayRequestId);
            return StatusCode(cfEx.IsClientRejection ? 422 : 502, new
            {
                status = "ReviewRequired",
                paymentConfirmed = false,
                order.LocalOrderId,
                gatewayHttpStatus = cfEx.HttpStatusCode,
                gatewayErrorCode = cfEx.GatewayCode,
                gatewayRequestId = cfEx.GatewayRequestId,
                message = !string.IsNullOrWhiteSpace(cfEx.GatewayMessage)
                    ? $"Cashfree recovery check failed ({cfEx.GatewayCode ?? $"HTTP {cfEx.HttpStatusCode}"}): {cfEx.GatewayMessage}"
                    : "Recovery outcome unavailable. Check the existing order before retrying."
            });
        }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            logger.LogWarning("QR recovery failed. HospitalId={HospitalId}, OrderId={OrderId}, ErrorType={ErrorType}",
                HospitalId, order.Id, ex.GetType().Name);
            return StatusCode(502, new
            {
                status = "ReviewRequired",
                paymentConfirmed = false,
                order.LocalOrderId,
                message = "Recovery outcome unavailable. Check the existing order before retrying."
            });
        }
    }

    // =====================================================
    // GET - HISTORICAL QR RECORD
    //
    // GET /api/hospital-payments/qrs/{id}
    //
    // Existing standalone QR records are retained for
    // financial history and audit purposes.
    //
    // Historical QR codes must not initiate new payments.
    // =====================================================

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(
        long id,
        CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";

        if (HospitalId <= 0)
            return Forbid();

        if (id <= 0)
        {
            return BadRequest(new
            {
                message = "Invalid QR record ID."
            });
        }

        // =================================================
        // LOAD HISTORICAL QR
        // =================================================

        var qr = await _db.HospitalPaymentQrs
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == id &&
                    x.HospitalId == HospitalId,
                ct);

        if (qr == null)
            return NotFound();

        // =================================================
        // VALIDATE ASSOCIATED BILLING RECORD
        // =================================================

        var bill = await _db.Billings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == qr.BillingId &&
                    x.HospitalId == HospitalId,
                ct);

        if (bill == null ||
            !CanAccess(bill) ||
            qr.BranchId != bill.BranchId)
        {
            return Forbid();
        }

        // =================================================
        // RETURN HISTORICAL QR DETAILS
        //
        // Never return an old payable QR image.
        // Never associate current merchant credentials
        // with a historical payment attempt.
        // =================================================

        return Ok(new
        {
            qr.Id,

            qr.LocalReference,

            qr.BillingId,

            qr.Amount,

            qr.Currency,

            qr.GatewayQrId,

            imageUrl = (string?)null,

            qr.Status,

            qr.ExpiresAtUtc,

            qr.PaidAtUtc,

            mode = qr.Mode,

            historical = true,

            canPay = false,

            merchantDetails = (object?)null,

            paymentDetails = new
            {
                invoiceId = bill.Id,

                billingType = bill.BillingType,

                amount = qr.Amount,

                currency = qr.Currency,

                purpose = "Hospital invoice payment"
            },

            message =
                "Historical QR record. Do not use " +
                "it to initiate a new payment."
        });
    }
}