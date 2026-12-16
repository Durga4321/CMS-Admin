using System;
using System.Linq;
using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using AuthDemo.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Controllers;

[ApiController]
[Authorize(Roles = "Patient")]
[Route("api/patient/appointments")]
public sealed class PatientAppointmentPaymentsController : ControllerBase
{
    private readonly AppDbContext _db;

    public PatientAppointmentPaymentsController(AppDbContext db)
    {
        _db = db;
    }

    public sealed class CreatePaymentOrderDto
    {
        [Required, StringLength(100)]
        public string IdempotencyKey { get; set; } = "";
    }

    public sealed class VerifyPaymentDto
    {
        [StringLength(100)]
        public string? LocalOrderId { get; set; }

        [StringLength(150)]
        public string? CashfreePaymentId { get; set; }
    }

    private string? PatientEmail => User.FindFirstValue(ClaimTypes.Email)
        ?? User.FindFirstValue("email");

    private int? HospitalId => int.TryParse(User.FindFirstValue("HospitalId"),
        out var id) && id > 0 ? id : null;

    private async Task<Patient?> GetPatientAsync(CancellationToken ct)
    {
        var email = PatientEmail;
        if (string.IsNullOrWhiteSpace(email)) return null;

        // A malformed hospital claim must not widen the identity lookup.
        var hospitalId = HospitalId;
        if (User.HasClaim(c => c.Type == "HospitalId") && !hospitalId.HasValue)
            return null;

        var query = _db.Patients.AsNoTracking()
            .Where(p => p.Email == email && p.HospitalId != null);
        if (hospitalId.HasValue)
            query = query.Where(p => p.HospitalId == hospitalId.Value);

        var patients = await query.Take(2).ToListAsync(ct);
        return patients.Count == 1 ? patients[0] : null;
    }

    private async Task<(bool Reconciled, HospitalPaymentAllocationService.OrderVerificationResult? Outcome)>
        ReconcileOpenAppointmentAttemptsAsync(
            int hospitalId,
            int patientId,
            int appointmentId,
            string? preferredLocalOrderId,
            string? paymentId,
            HospitalPaymentAllocationService? allocation,
            ILogger<PatientAppointmentPaymentsController>? logger,
            CancellationToken ct)
    {
        if (allocation == null)
            return (false, null);

        var openAttempts = await _db.PatientAppointmentPayments.AsNoTracking()
            .Where(p => p.AppointmentId == appointmentId && p.PatientId == patientId &&
                p.HospitalId == hospitalId && !p.AllocationCompleted && !p.RequiresManualReview &&
                p.Provider == "Cashfree" && p.HospitalLocalOrderId != null &&
                (p.Status == PatientAppointmentPayment.StatusCreating ||
                 p.Status == PatientAppointmentPayment.StatusPending ||
                 p.Status == PatientAppointmentPayment.StatusExpired ||
                 p.Status == PatientAppointmentPayment.StatusFailed))
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Take(5)
            .ToListAsync(ct);

        if (openAttempts.Count == 0)
            return (false, null);

        if (!string.IsNullOrWhiteSpace(preferredLocalOrderId))
        {
            var normalizedPreferred = preferredLocalOrderId.Trim();
            openAttempts = openAttempts
                .OrderByDescending(p => string.Equals(p.HospitalLocalOrderId, normalizedPreferred, StringComparison.Ordinal))
                .ThenByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .ToList();
        }

        HospitalPaymentAllocationService.OrderVerificationResult? lastOutcome = null;
        foreach (var attempt in openAttempts)
        {
            var order = await _db.HospitalPaymentOrders.AsNoTracking().SingleOrDefaultAsync(
                o => o.LocalOrderId == attempt.HospitalLocalOrderId &&
                     o.HospitalId == hospitalId && o.PatientId == patientId &&
                     o.BillingId == attempt.BillingId, ct);
            if (order == null)
                continue;

            try
            {
                var usePaymentId = string.IsNullOrWhiteSpace(preferredLocalOrderId) ||
                    string.Equals(attempt.HospitalLocalOrderId, preferredLocalOrderId.Trim(), StringComparison.Ordinal)
                    ? paymentId
                    : null;
                var outcome = await allocation.VerifyAndAllocateOrderAsync(order, usePaymentId, ct);
                lastOutcome = outcome;
                if (outcome.IsAllocated)
                    return (true, outcome);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger?.LogWarning(ex,
                    "Passive Cashfree reconciliation failed for AppointmentId={AppointmentId}, LocalOrderId={LocalOrderId}",
                    appointmentId, order.LocalOrderId);
            }
        }

        return (false, lastOutcome);
    }

    private async Task<object> BuildPaymentStatusPayloadAsync(
        int hospitalId,
        Patient patient,
        Appointment appointment,
        string statusSource,
        HospitalPaymentAllocationService.OrderVerificationResult? outcome,
        CancellationToken ct)
    {
        var attempts = await _db.PatientAppointmentPayments.AsNoTracking()
            .Where(p => p.AppointmentId == appointment.Id && p.PatientId == patient.Id &&
                p.HospitalId == hospitalId)
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .ToListAsync(ct);

        // NotMapped model properties must be evaluated after materialization.
        // These flags describe stored evidence, not a fresh gateway verification.
        var paymentAttempts = attempts.Select(p => new
        {
            p.Id,
            p.Amount,
            p.Currency,
            p.Status,
            p.CreatedAt,
            p.ExpiresAt,
            p.CapturedAt,
            p.Provider,
            p.Mode,
            p.LocalOrderId,
            p.GatewayPaymentVerified,
            p.AllocationCompleted,
            p.RequiresManualReview,
            isSandbox = p.IsSandboxPayment,
            paymentConfirmed = p.HasConfirmedAllocation,
            financialAllocationCompleted = p.HasConfirmedAllocation,
            realPaymentConfirmed = p.HasConfirmedLiveAllocation
        }).ToList();

        var hasConfirmed = attempts.Any(p => p.HasConfirmedAllocation) ||
            string.Equals(appointment.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase);

        decimal? outstandingAmount = null;
        var opBill = await _db.Billings.AsNoTracking()
            .Where(b => b.HospitalId == hospitalId && b.PatientId == patient.Id &&
                b.AppointmentId == appointment.Id && b.BillingType == "OP")
            .OrderByDescending(b => b.Id)
            .FirstOrDefaultAsync(ct);
        if (opBill != null)
        {
            var paid = await _db.BillingPaymentTransactions.AsNoTracking()
                .Where(t => t.HospitalId == hospitalId && t.BillingId == opBill.Id && t.Status == "Paid")
                .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
            var refunded = await _db.HospitalPaymentRefunds.AsNoTracking()
                .Where(r => r.HospitalId == hospitalId && r.BillingId == opBill.Id &&
                    (r.Status == "processed" || r.Status == "SUCCESS"))
                .SumAsync(r => (decimal?)r.Amount, ct) ?? 0m;
            outstandingAmount = Math.Max(0m, opBill.TotalAmount - Math.Max(0m, paid - refunded));
        }

        return new
        {
            appointmentId = appointment.Id,
            appointmentStatus = appointment.Status,
            paymentStatus = appointment.PaymentStatus,
            consultationFee = appointment.ConsultationFee,
            outstandingAmount,
            mode = attempts.FirstOrDefault()?.Mode,
            paymentMode = appointment.PaymentMode,
            paymentAttempts,
            hasConfirmedCashfreeAllocation = attempts.Any(p => p.HasConfirmedAllocation),
            hasConfirmedSandboxAllocation = attempts.Any(p => p.HasConfirmedTestAllocation),
            hasConfirmedLiveAllocation = attempts.Any(p => p.HasConfirmedLiveAllocation),
            isAllocated = hasConfirmed,
            allocationStatus = hasConfirmed ? "Allocated" : "Pending",
            verificationStatus = outcome?.Status,
            awaitingPayment = outcome?.Status == "AwaitingPayment",
            statusSource
        };
    }

    // Existing read-only response fields are preserved.
    [HttpGet("{appointmentId:int}/payment-status")]
    public async Task<IActionResult> GetPaymentStatus(
        int appointmentId,
        CancellationToken cancellationToken,
        [FromServices] HospitalPaymentAllocationService? allocation = null,
        [FromServices] ILogger<PatientAppointmentPaymentsController>? logger = null)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (appointmentId <= 0)
            return BadRequest(new { message = "Invalid appointment ID." });

        var patient = await GetPatientAsync(cancellationToken);
        if (patient == null || patient.HospitalId is null or <= 0)
            return Unauthorized(new { message = "Patient authentication required." });

        var hospitalId = patient.HospitalId.Value;
        var appointment = await _db.Appointments.AsNoTracking().FirstOrDefaultAsync(
            a => a.Id == appointmentId && a.PatientId == patient.Id &&
                a.HospitalId == hospitalId, cancellationToken);
        if (appointment == null)
            return NotFound(new { message = "Appointment not found." });

        var (reconciled, outcome) = await ReconcileOpenAppointmentAttemptsAsync(
            hospitalId, patient.Id, appointmentId, null, null, allocation, logger, cancellationToken);
        if (reconciled)
        {
            appointment = await _db.Appointments.AsNoTracking().FirstAsync(
                a => a.Id == appointmentId && a.PatientId == patient.Id &&
                    a.HospitalId == hospitalId, cancellationToken);
        }

        return Ok(await BuildPaymentStatusPayloadAsync(
            hospitalId, patient, appointment,
            reconciled ? "GatewayVerified" : "LocalDatabase",
            outcome, cancellationToken));
    }

    [HttpPost("{appointmentId:int}/payment-verify")]
    public async Task<IActionResult> VerifyPayment(
        int appointmentId,
        [FromBody] VerifyPaymentDto? dto,
        [FromServices] HospitalPaymentAllocationService allocation,
        [FromServices] ILogger<PatientAppointmentPaymentsController> logger,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (appointmentId <= 0)
            return BadRequest(new { message = "Invalid appointment ID." });

        var hospitalId = HospitalId;
        if (!hospitalId.HasValue)
            return Unauthorized(new { message = "Hospital-scoped patient authentication required." });
        var patient = await GetPatientAsync(cancellationToken);
        if (patient == null || patient.HospitalId != hospitalId.Value)
            return Unauthorized(new { message = "Patient authentication required." });

        var appointment = await _db.Appointments.AsNoTracking().FirstOrDefaultAsync(
            a => a.Id == appointmentId && a.PatientId == patient.Id &&
                a.HospitalId == hospitalId.Value, cancellationToken);
        if (appointment == null)
            return NotFound(new { message = "Appointment not found." });

        var (reconciled, outcome) = await ReconcileOpenAppointmentAttemptsAsync(
            hospitalId.Value, patient.Id, appointmentId,
            dto?.LocalOrderId, dto?.CashfreePaymentId, allocation, logger, cancellationToken);

        appointment = await _db.Appointments.AsNoTracking().FirstAsync(
            a => a.Id == appointmentId && a.PatientId == patient.Id &&
                a.HospitalId == hospitalId.Value, cancellationToken);

        if (outcome != null && outcome.StatusCode == 502)
            return StatusCode(502, new { status = outcome.Status, message = outcome.Message });
        if (outcome != null && outcome.StatusCode == 400)
            return BadRequest(new { message = outcome.Message });
        if (outcome != null && outcome.StatusCode == 409 && outcome.Status == "ReviewRequired")
            return Conflict(new { status = outcome.Status, message = outcome.Message });

        return Ok(await BuildPaymentStatusPayloadAsync(
            hospitalId.Value, patient, appointment,
            reconciled ? "GatewayVerified" : "GatewayChecked",
            outcome, cancellationToken));
    }

    // The amount and merchant are resolved by the shared hospital order service.
    // Never accept a patient ID, hospital ID or amount from the request body.
    [HttpPost("{appointmentId:int}/payment-order")]
    public async Task<IActionResult> CreatePaymentOrder(
        int appointmentId,
        [FromBody] CreatePaymentOrderDto dto,
        [FromServices] HospitalPaymentOrderService orders,
        [FromServices] IConfiguration configuration,
        CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (appointmentId <= 0 || dto == null ||
            string.IsNullOrWhiteSpace(dto.IdempotencyKey) ||
            dto.IdempotencyKey.Length > 100 ||
            dto.IdempotencyKey != dto.IdempotencyKey.Trim())
            return BadRequest(new { message = "Valid appointment ID and stable idempotency key required." });

        var header = Request.Headers["Idempotency-Key"];
        if (header.Count > 1 || (header.Count == 1 &&
            !string.Equals(header[0], dto.IdempotencyKey, StringComparison.Ordinal)))
            return BadRequest(new { message = "Conflicting idempotency keys." });

        // Require an explicit hospital claim for financial operations.
        var hospitalId = HospitalId;
        if (!hospitalId.HasValue)
            return Unauthorized(new { message = "Hospital-scoped patient authentication required." });
        var patient = await GetPatientAsync(ct);
        if (patient == null || patient.HospitalId != hospitalId.Value)
            return Unauthorized(new { message = "Patient authentication required." });

        var appointment = await _db.Appointments.AsNoTracking().SingleOrDefaultAsync(
            a => a.Id == appointmentId && a.PatientId == patient.Id &&
                a.HospitalId == hospitalId.Value, ct);
        if (appointment == null)
            return NotFound(new { message = "Appointment not found." });

        if (!configuration.GetValue<bool>("Payments:AppointmentCashfree:Enabled"))
            return StatusCode(503, new { status = "IntegrationPending", message = "Online appointment payments are disabled." });

        if (appointment.BranchId is not > 0 ||
            string.Equals(appointment.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(appointment.Status, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(appointment.Status, "Canceled", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(appointment.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { message = "Appointment is not eligible for a new online payment." });

        // Require an existing OP invoice; do not create a duplicate bill here.
        // The shared service rechecks invoice ownership and reserves funds.
        return await orders.CreateForAppointmentAsync(hospitalId.Value, patient.Id,
            appointmentId, dto.IdempotencyKey, ct);
    }
}
