using System;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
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
// CASHFREE - CREATE HOSPITAL PAYMENT LINK DTO
// =====================================================

public sealed class CreateHospitalPaymentLinkDto
{
    [Range(1, int.MaxValue)]
    public int BillingId { get; set; }

    // Null means the entire available invoice balance.
    // A positive amount means a selected partial payment.

    public decimal? Amount { get; set; }

    // Stable key used to prevent duplicate payment links.

    [MaxLength(100)]
    public string? IdempotencyKey { get; set; }

    // Default requested validity is 24 hours.
    // The service must also enforce Cashfree restrictions.

    [Range(1, 168)]
    public int ExpiryHours { get; set; } = 24;

    [MaxLength(300)]
    public string? Purpose { get; set; }
}

// =====================================================
// CASHFREE - REVOKE PAYMENT LINK DTO
// =====================================================

public sealed class RevokeHospitalPaymentLinkDto
{
    [MaxLength(300)]
    public string? Reason { get; set; }
}

// =====================================================
// CASHFREE - HOSPITAL PAYMENT LINKS CONTROLLER
//
// Supports:
// 1. Amount-based payment links.
// 2. Full and partial invoice payments.
// 3. Hospital-specific merchant credentials.
// 4. Branch merchant inheritance.
// 5. Duplicate request protection.
// 6. Payment link status.
// 7. Payment link reconciliation.
// 8. Payment link revocation.
// 9. Historical payment links.
//
// The payment link service owns gateway operations,
// invoice reservations and financial allocation.
// =====================================================

[ApiController]
[Route("api/hospital-payments/links")]
[Authorize(Roles = "Receptionist,Admin,Pharmacist")]
[RequirePermission("Billing")]
public sealed class HospitalPaymentLinksController
    : ControllerBase
{
    private readonly AppDbContext _db;

    private readonly PaymentMerchantRouter _router;

    private readonly HospitalPaymentLinkService _links;

    // =====================================================
    // DEPENDENCY INJECTION
    // =====================================================

    public HospitalPaymentLinksController(
        AppDbContext db,
        PaymentMerchantRouter router,
        HospitalPaymentLinkService links)
    {
        _db = db;
        _router = router;
        _links = links;
    }

    // =====================================================
    // AUTHENTICATED HOSPITAL
    // =====================================================

    private int HospitalId =>
        int.TryParse(
            User.FindFirstValue("HospitalId"),
            out var id)
            ? id : 0;

    // =====================================================
    // AUTHENTICATED BRANCH
    // =====================================================

    private int? BranchId =>
        int.TryParse(
            User.FindFirstValue("BranchId"),
            out var id)
            ? id : null;

    // =====================================================
    // AUTHENTICATED STAFF MEMBER
    // =====================================================

    private int? UserId =>
        int.TryParse(
            User.FindFirstValue(
                ClaimTypes.NameIdentifier),
            out var id)
            ? id : null;

    // =====================================================
    // BILLING ACCESS VALIDATION
    // =====================================================

    private bool CanAccessBill(Billing bill)
    {
        if (HospitalId <= 0 ||
            bill.HospitalId != HospitalId)
        {
            return false;
        }

        if (!User.IsInRole("Admin"))
        {
            if (!BranchId.HasValue ||
                BranchId.Value <= 0 ||
                bill.BranchId != BranchId.Value)
            {
                return false;
            }
        }

        if (User.IsInRole("Pharmacist"))
        {
            return string.Equals(
                bill.BillingType,
                "Pharmacy",
                StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    // =====================================================
    // VALIDATE EXISTING PAYMENT LINK OWNERSHIP
    // =====================================================

    private bool CanAccessLink(
        HospitalPaymentLink link,
        Billing bill)
    {
        if (!CanAccessBill(bill) ||
            link.HospitalId != HospitalId ||
            link.BillingId != bill.Id)
        {
            return false;
        }

        if (link.BranchId.HasValue &&
            link.BranchId != bill.BranchId)
        {
            return false;
        }

        if (link.PatientId.HasValue &&
            link.PatientId != bill.PatientId)
        {
            return false;
        }

        // New Cashfree links must retain the original
        // invoice branch and patient identity.

        if (link.Provider == "Cashfree" &&
            (link.BranchId != bill.BranchId ||
             link.PatientId != bill.PatientId))
        {
            return false;
        }

        return true;
    }

    // =====================================================
    // VALIDATE IDEMPOTENCY KEY
    // =====================================================

    private static bool IsValidIdempotencyKey(
        string? key)
    {
        if (string.IsNullOrWhiteSpace(key) ||
            key.Length > 100 ||
            key != key.Trim())
        {
            return false;
        }

        foreach (var character in key)
        {
            var valid =
                (character >= 'a' &&
                 character <= 'z') ||

                (character >= 'A' &&
                 character <= 'Z') ||

                (character >= '0' &&
                 character <= '9') ||

                character == '-' ||
                character == '_';

            if (!valid)
                return false;
        }

        return true;
    }

    // =====================================================
    // POST - CREATE CASHFREE PAYMENT LINK
    //
    // POST /api/hospital-payments/links
    //
    // Supports full or partial payment amounts.
    //
    // The payment link service must:
    //
    // 1. Reserve the available invoice balance.
    // 2. Validate and pin the merchant credential.
    // 3. Persist the link ID and mutation key.
    // 4. Generate the Cashfree-hosted payment URL.
    // 5. Preserve uncertain gateway requests.
    // =====================================================

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateHospitalPaymentLinkDto dto,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";

        // =================================================
        // VALIDATE HOSPITAL
        // =================================================

        if (HospitalId <= 0)
            return Forbid();

        // =================================================
        // VALIDATE REQUEST
        // =================================================

        if (dto == null || dto.BillingId <= 0)
        {
            return BadRequest(new
            {
                message = "Valid BillingId is required."
            });
        }

        // =================================================
        // VALIDATE PAYMENT AMOUNT
        // =================================================

        if (dto.Amount.HasValue &&
            (dto.Amount.Value <= 0m ||
             decimal.Round(dto.Amount.Value, 2) !=
                 dto.Amount.Value))
        {
            return BadRequest(new
            {
                message =
                    "Payment amount must be positive " +
                    "with at most two decimal places."
            });
        }

        // =================================================
        // VALIDATE EXPIRATION
        // =================================================

        if (dto.ExpiryHours < 1 ||
            dto.ExpiryHours > 168)
        {
            return BadRequest(new
            {
                message =
                    "ExpiryHours must be between 1 and 168."
            });
        }

        // =================================================
        // VALIDATE PAYMENT PURPOSE
        // =================================================

        var purpose = dto.Purpose?.Trim();

        if (purpose?.Length > 300)
        {
            return BadRequest(new
            {
                message =
                    "Payment purpose cannot exceed 300 characters."
            });
        }

        if (string.IsNullOrWhiteSpace(purpose))
        {
            purpose = "Hospital invoice payment";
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
            !string.IsNullOrEmpty(dto.IdempotencyKey) &&
            !string.Equals(
                headerKey,
                dto.IdempotencyKey,
                StringComparison.Ordinal))
        {
            return BadRequest(new
            {
                message =
                    "Conflicting idempotency keys."
            });
        }

        var idempotencyKey =
            string.IsNullOrEmpty(headerKey)
                ? dto.IdempotencyKey
                : headerKey;

        if (!IsValidIdempotencyKey(idempotencyKey))
        {
            return BadRequest(new
            {
                message =
                    "A valid stable idempotency key " +
                    "of at most 100 characters is required. " +
                    "Use letters, numbers, hyphens " +
                    "and underscores."
            });
        }

        // =================================================
        // LOAD INVOICE
        // =================================================

        var bill = await _db.Billings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == dto.BillingId &&
                    x.HospitalId == HospitalId,
                cancellationToken);

        if (bill == null)
        {
            return NotFound(new
            {
                message = "Invoice not found."
            });
        }

        // =================================================
        // VALIDATE HOSPITAL AND BRANCH ACCESS
        // =================================================

        if (!CanAccessBill(bill))
            return Forbid();

        // =================================================
        // VALIDATE INVOICE TOTAL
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

        if (dto.Amount.HasValue &&
            dto.Amount.Value > bill.TotalAmount)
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
        // PREVENT PAYMENT FOR CANCELLED INVOICES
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
                    "Cannot create a payment link for " +
                    "a cancelled or voided invoice."
            });
        }

        // =================================================
        // VALIDATE HOSPITAL CASHFREE MERCHANT
        //
        // Branches inherit the parent hospital's merchant.
        //
        // The service must independently validate and
        // pin the original merchant again.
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
                cancellationToken);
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

        cancellationToken.ThrowIfCancellationRequested();

        // =================================================
        // CREATE AMOUNT-BASED CASHFREE PAYMENT LINK
        //
        // Never generate another financial reservation
        // directly inside this controller.
        //
        // The shared service owns:
        //
        // - Secure public token generation.
        // - Token hashing.
        // - Invoice balance reservation.
        // - Cashfree link creation.
        // - Merchant credential pinning.
        // - Gateway idempotency.
        // - Gateway response validation.
        // =================================================

        return await _links.CreateAsync(
            HospitalId,
            bill,
            dto.Amount,
            idempotencyKey!,
            dto.ExpiryHours,
            purpose,
            UserId,
            cancellationToken);
    }

    // =====================================================
    // GET - PAYMENT LINK STATUS
    //
    // GET /api/hospital-payments/links/{id}
    //
    // Reads local payment link status.
    // Does not independently verify the gateway.
    // =====================================================

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(
        long id,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";

        if (HospitalId <= 0)
            return Forbid();

        if (id <= 0)
        {
            return BadRequest(new
            {
                message = "Invalid payment link ID."
            });
        }

        // =================================================
        // LOAD PAYMENT LINK
        // =================================================

        var paymentLink =
            await _db.HospitalPaymentLinks
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x =>
                        x.Id == id &&
                        x.HospitalId == HospitalId,
                    cancellationToken);

        if (paymentLink == null)
        {
            return NotFound(new
            {
                message = "Payment link not found."
            });
        }

        // =================================================
        // LOAD ASSOCIATED INVOICE
        // =================================================

        var bill = await _db.Billings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == paymentLink.BillingId &&
                    x.HospitalId == HospitalId,
                cancellationToken);

        if (bill == null ||
            !CanAccessLink(paymentLink, bill))
        {
            return Forbid();
        }

        // =================================================
        // VALIDATE CONFIRMED FINANCIAL ALLOCATION
        //
        // A link marked Paid must also have the exact
        // original payment order and both financial
        // ledger records.
        // =================================================

        var paymentConfirmed = false;

        if (paymentLink.Provider == "Cashfree" &&
            paymentLink.IsPaid &&
            paymentLink.HospitalPaymentOrderId.HasValue &&
            paymentLink.CashfreeCredentialId is > 0 &&
            paymentLink.Mode is ("Test" or "Live"))
        {
            var order = await _db.HospitalPaymentOrders
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x =>
                        x.Id ==
                            paymentLink.HospitalPaymentOrderId.Value &&
                        x.HospitalId == HospitalId,
                    cancellationToken);

            if (order != null &&
                order.Status == "Captured" &&
                order.BillingId == bill.Id &&
                order.BranchId == bill.BranchId &&
                order.PatientId == bill.PatientId &&
                order.CashfreeCredentialId ==
                    paymentLink.CashfreeCredentialId &&
                order.Mode == paymentLink.Mode &&
                order.Currency == "INR" &&
                order.Amount == paymentLink.Amount &&
                order.GatewayOrderId ==
                    paymentLink.GatewayOrderId &&
                order.GatewayPaymentId ==
                    paymentLink.GatewayPaymentId)
            {
                var matchingCaptures =
                    await _db.HospitalPaymentTransactions
                        .AsNoTracking()
                        .CountAsync(
                            x =>
                                x.GatewayPaymentId ==
                                    paymentLink.GatewayPaymentId,
                            cancellationToken);

                var matchingLedgers =
                    await _db.BillingPaymentTransactions
                        .AsNoTracking()
                        .CountAsync(
                            x =>
                                x.PaymentMethod == "Cashfree" &&
                                x.ReferenceNumber ==
                                    paymentLink.GatewayPaymentId,
                            cancellationToken);

                if (matchingCaptures == 1 &&
                    matchingLedgers == 1)
                {
                    paymentConfirmed =
                        await _db.HospitalPaymentTransactions
                            .AsNoTracking()
                            .AnyAsync(
                                x =>
                                    x.Id ==
                                        paymentLink
                                            .HospitalPaymentTransactionId &&
                                    x.HospitalId == HospitalId &&
                                    x.BillingId == bill.Id &&
                                    x.HospitalPaymentOrderId ==
                                        order.Id &&
                                    x.HospitalPaymentQrId == null &&
                                    x.PaymentSource == "Order" &&
                                    x.Mode == order.Mode &&
                                    x.Status == "Captured" &&
                                    x.GatewayOrderId ==
                                        order.GatewayOrderId &&
                                    x.GatewayPaymentId ==
                                        order.GatewayPaymentId &&
                                    x.Amount == order.Amount &&

                                    _db.BillingPaymentTransactions.Any(
                                        ledger =>
                                            ledger.Id ==
                                                x.BillingPaymentTransactionId &&
                                            ledger.HospitalId ==
                                                HospitalId &&
                                            ledger.BillingId ==
                                                bill.Id &&
                                            ledger.BranchId ==
                                                bill.BranchId &&
                                            ledger.PaymentMethod ==
                                                "Cashfree" &&
                                            ledger.Status == "Paid" &&
                                            ledger.Amount ==
                                                order.Amount &&
                                            ledger.ReferenceNumber ==
                                                order.GatewayPaymentId),
                                cancellationToken);
                }
            }
        }

        var requiresReview =
            paymentLink.RequiresManualReview ||

            paymentLink.Status ==
                HospitalPaymentLink.StatusReviewRequired ||

            (paymentLink.Status ==
                HospitalPaymentLink.StatusPaid &&
             !paymentConfirmed);

        // =================================================
        // DETERMINE LINK DISPLAY STATUS
        //
        // Local expiry must not automatically release
        // the reserved invoice amount.
        // =================================================

        var historical =
            string.IsNullOrWhiteSpace(
                paymentLink.Provider);

        var status = requiresReview
            ? HospitalPaymentLink.StatusReviewRequired
            : paymentLink.Status ??
                (paymentLink.IsActive
                    ? "Active"
                    : "Inactive");

        // =================================================
        // RETURN PAYMENT LINK STATUS
        //
        // Never return original public token or token hash.
        // Never return merchant credentials.
        // =================================================

        return Ok(new
        {
            paymentLinkId = paymentLink.Id,

            paymentLink.BillingId,

            paymentLink.BranchId,

            paymentLink.Amount,

            paymentLink.Currency,

            paymentLink.PaidAmount,

            paymentLink.Provider,

            paymentLink.Mode,

            paymentLink.GatewayLinkId,

            paymentLink.GatewayOrderId,

            paymentLink.GatewayPaymentId,

            status,

            historical,

            isActive = paymentLink.IsActive &&
                       !requiresReview &&
                       !paymentConfirmed,

            paymentLinkUrl = paymentLink.IsActive &&
                             !requiresReview &&
                             !paymentConfirmed &&
                             !historical
                ? paymentLink.GatewayPaymentLinkUrl
                : null,

            isExpired = paymentLink.IsExpired,

            paymentConfirmed,

            requiresManualReview = requiresReview,

            paymentLink.CreatedAtUtc,

            paymentLink.ExpiresAtUtc,

            paymentLink.GatewayExpiresAtUtc,

            paymentLink.RevokedAtUtc,

            paymentLink.PaidAtUtc,

            billingStatus = bill.Status,

            invoiceAmount = bill.TotalAmount,

            message = paymentConfirmed
                ? "Payment verified and allocated."

                : requiresReview
                    ? "Payment link requires reconciliation."

                    : historical
                        ? "Historical token-based payment link."

                        : "Payment link status loaded."
        });
    }

    // =====================================================
    // POST - RECONCILE CASHFREE PAYMENT LINK
    //
    // POST /api/hospital-payments/links/{id}/reconcile
    //
    // The service must independently verify:
    //
    // - Original merchant credentials.
    // - Cashfree link identity.
    // - Linked gateway order identity.
    // - Successful payment identity.
    // - Payment amount and currency.
    // - Financial allocation.
    // =====================================================

    [HttpPost("{id:long}/reconcile")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Reconcile(
        long id,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";

        if (HospitalId <= 0)
            return Forbid();

        if (id <= 0)
        {
            return BadRequest(new
            {
                message = "Invalid payment link ID."
            });
        }

        var paymentLink =
            await _db.HospitalPaymentLinks
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x =>
                        x.Id == id &&
                        x.HospitalId == HospitalId,
                    cancellationToken);

        if (paymentLink == null)
        {
            return NotFound(new
            {
                message = "Payment link not found."
            });
        }

        var bill = await _db.Billings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == paymentLink.BillingId &&
                    x.HospitalId == HospitalId,
                cancellationToken);

        if (bill == null ||
            !CanAccessLink(paymentLink, bill))
        {
            return Forbid();
        }

        // Historical token-based links do not have
        // a verified Cashfree hosted-link identity.

        if (paymentLink.Provider != "Cashfree" ||
            paymentLink.CashfreeCredentialId is null or <= 0 ||
            string.IsNullOrWhiteSpace(
                paymentLink.GatewayLinkId))
        {
            return Conflict(new
            {
                message =
                    "This payment link has no verified " +
                    "Cashfree merchant or gateway mapping."
            });
        }

        // The service must also reconcile expired or
        // revoked links if a successful payment exists.

        return await _links.ReconcileAsync(
            HospitalId,
            id,
            cancellationToken);
    }

    // =====================================================
    // POST - REVOKE PAYMENT LINK
    //
    // POST /api/hospital-payments/links/{id}/revoke
    //
    // Historical links:
    // Disable local token access.
    //
    // Cashfree hosted links:
    // Request gateway cancellation and verify the
    // outcome before releasing the reserved balance.
    // =====================================================

    [HttpPost("{id:long}/revoke")]
    public async Task<IActionResult> Revoke(
        long id,
        [FromQuery] string? reason,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";

        if (HospitalId <= 0)
            return Forbid();

        if (id <= 0)
        {
            return BadRequest(new
            {
                message = "Invalid payment link ID."
            });
        }

        reason = reason?.Trim();

        if (reason?.Length > 300)
        {
            return BadRequest(new
            {
                message =
                    "Revocation reason cannot exceed 300 characters."
            });
        }

        // =================================================
        // LOAD PAYMENT LINK
        // =================================================

        var paymentLink =
            await _db.HospitalPaymentLinks
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x =>
                        x.Id == id &&
                        x.HospitalId == HospitalId,
                    cancellationToken);

        if (paymentLink == null)
        {
            return NotFound(new
            {
                message = "Payment link not found."
            });
        }

        // =================================================
        // VALIDATE INVOICE ACCESS
        // =================================================

        var bill = await _db.Billings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.Id == paymentLink.BillingId &&
                    x.HospitalId == HospitalId,
                cancellationToken);

        if (bill == null ||
            !CanAccessLink(paymentLink, bill))
        {
            return Forbid();
        }

        // =================================================
        // REVOKE HISTORICAL TOKEN-BASED LINK
        //
        // Preserve the original functionality for old
        // records that do not have a payment provider.
        // =================================================

        if (string.IsNullOrWhiteSpace(
                paymentLink.Provider))
        {
            if (paymentLink.RevokedAtUtc.HasValue)
            {
                return Ok(new
                {
                    message =
                        "Payment link already revoked.",

                    paymentLinkId = paymentLink.Id
                });
            }

            var now = DateTime.UtcNow;

            var updated =
                await _db.HospitalPaymentLinks
                    .Where(
                        x =>
                            x.Id == id &&
                            x.HospitalId == HospitalId &&
                            x.BillingId == bill.Id &&
                            (x.Provider == null ||
                             x.Provider == "") &&
                            x.GatewayLinkId == null &&
                            x.RevokedAtUtc == null)
                    .ExecuteUpdateAsync(
                        setters => setters

                            .SetProperty(
                                x => x.RevokedAtUtc,
                                now)

                            .SetProperty(
                                x => x.RevokedByUserId,
                                UserId)

                            .SetProperty(
                                x => x.RevocationReason,
                                reason)

                            .SetProperty(
                                x => x.UpdatedAtUtc,
                                now),

                        cancellationToken);

            if (updated != 1)
            {
                return Conflict(new
                {
                    message =
                        "Payment link state changed. " +
                        "Reload before retrying."
                });
            }

            return Ok(new
            {
                message =
                    "Historical payment link revoked successfully.",

                paymentLinkId = id,

                revokedAtUtc = now,

                historical = true
            });
        }

        // =================================================
        // VALIDATE CASHFREE LINK
        // =================================================

        if (paymentLink.Provider != "Cashfree" ||
            paymentLink.CashfreeCredentialId is null or <= 0 ||
            string.IsNullOrWhiteSpace(
                paymentLink.GatewayLinkId))
        {
            return Conflict(new
            {
                message =
                    "Payment link requires merchant " +
                    "identity reconciliation."
            });
        }

        // =================================================
        // PREVENT CANCELLATION OF PAID LINKS
        //
        // A completed payment requires a refund,
        // not payment link cancellation.
        // =================================================

        if (paymentLink.Status ==
                HospitalPaymentLink.StatusPaid ||
            paymentLink.IsPaid)
        {
            return Conflict(new
            {
                message =
                    "A paid payment link cannot be revoked. " +
                    "Use the refund API if a refund is required."
            });
        }

        // =================================================
        // CANCEL CASHFREE HOSTED PAYMENT LINK
        //
        // Never mark a hosted link cancelled based only
        // on local revocation.
        //
        // The service must verify Cashfree cancellation,
        // check for successful payments and release
        // reservations only when it is safe.
        // =====================================================

        return await _links.RevokeAsync(
            HospitalId,
            id,
            UserId,
            reason,
            cancellationToken);
    }
}