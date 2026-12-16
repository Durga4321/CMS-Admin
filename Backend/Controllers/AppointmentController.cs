using AuthDemo.Authorization;
using AuthDemo.Helpers;
using AuthDemo.Data;
using AuthDemo.DTOs;
using AuthDemo.Models;
using AuthDemo.Services;
using AuthDemo.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Controllers;

[ApiController]
[RequirePermission("Appointments")]

[Route("api/[controller]")]
[Authorize]
public class AppointmentController
    : ControllerBase
{
    private readonly IAppointmentService
        _appointmentService;

    private readonly AppDbContext
        _context;

    private readonly ILogger<AppointmentController>?
        _logger;

    public AppointmentController(
        IAppointmentService appointmentService,
        AppDbContext context,
        ILogger<AppointmentController>? logger = null)
    {
        _appointmentService =
            appointmentService;

        _context =
            context;

        _logger = logger;
    }



    // =====================================================
    // GET HOSPITAL ID
    // =====================================================

    private int GetHospitalId() =>
        int.TryParse(User.FindFirstValue("HospitalId"), out var id) ? id : 0;

    // =====================================================
    // GET ROLE
    // =====================================================
    private string GetRole() =>
        User.FindFirstValue(ClaimTypes.Role) ??
        User.FindFirstValue("role") ?? string.Empty;

    // =====================================================
    // GET DOCTOR ID
    // =====================================================
    private int GetDoctorId() =>
        int.TryParse(User.FindFirstValue("DoctorId"), out var id) ? id : 0;

    private int? GetBranchId() =>
        int.TryParse(User.FindFirstValue("BranchId"), out var id) ? id : null;

    // =====================================================
    // CREATE APPOINTMENT
    // =====================================================

    [Authorize(Roles = "Admin,Receptionist")]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] BookSlotDto dto)
    {
        var hospitalId = GetHospitalId();
        if (hospitalId <= 0)
            return Unauthorized(new { message = "Invalid HospitalId in authentication token." });

        if (dto == null)
            return BadRequest(new { message = "Appointment details are required." });

        if (dto.Date == default)
            return BadRequest(new { message = "A valid appointment date is required." });

        // A receptionist must not book an appointment in another branch.
        // This check supplements, rather than replaces, the service's
        // doctor/branch/slot availability and conflict checks.
        if (User.IsInRole("Receptionist"))
        {
            var assignedBranchId = GetBranchId();
            if (!assignedBranchId.HasValue || assignedBranchId.Value <= 0)
                return StatusCode(403, new { message = "Receptionist branch is missing from the authentication token." });

            if (dto.BranchId != assignedBranchId)
                return Forbid();
        }

        // Gateway payments must begin with an unpaid appointment and OP invoice.
        // Never trust a client-supplied Paid status or gateway transaction ID.
        var paymentMode = dto.PaymentMode?.Trim();
        if (string.Equals(paymentMode, "Razorpay", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Razorpay is no longer supported for new appointments." });

        if (string.Equals(paymentMode, "Cashfree", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(paymentMode, "Online", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(dto.PaymentStatus, "Pending", StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrWhiteSpace(dto.TransactionId))
                return BadRequest(new { message = "Cashfree bookings must start Pending without a transaction ID." });

            // Keep disabled until AppointmentService creates an unpaid OP bill.
            var configuration = HttpContext.RequestServices.GetService(
                typeof(Microsoft.Extensions.Configuration.IConfiguration))
                as Microsoft.Extensions.Configuration.IConfiguration;
            if (!bool.TryParse(configuration?["Payments:AppointmentCashfree:Enabled"], out var enabled) || !enabled)
                return StatusCode(503, new { message = "Cashfree appointment booking is not enabled yet." });

            dto.PaymentMode = "Cashfree";
            dto.PaymentStatus = "Pending";
            dto.TransactionId = null;
        }
        else if (paymentMode is not ("Cash" or "Card" or "UPI"))
        {
            return BadRequest(new { message = "Supported payment modes: Cash, Card, UPI, Cashfree or Online." });
        }

        try
        {
            var booked = await _appointmentService.CreateAsync(dto, hospitalId);
            return Ok(new
            {
                message = string.Equals(booked.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase)
                    ? "Appointment booked successfully"
                    : "Appointment reserved. Complete Cashfree payment to confirm.",
                appointmentId = booked.AppointmentId,
                billingId = booked.BillingId,
                branchId = booked.BranchId,
                tokenNumber = booked.TokenNumber,
                consultationFee = booked.ConsultationFee,
                paymentMode = booked.PaymentMode,
                paymentStatus = booked.PaymentStatus,
                appointmentDate = dto.Date.Date.ToString("yyyy-MM-dd"),
                appointmentTime = dto.StartTime
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            // Booking conflicts and unavailable slots are business-rule errors.
            return Conflict(new { message = ex.Message });
        }
        catch (DbUpdateException ex)
        {
            _logger?.LogError(
                ex,
                "Database error while booking appointment. HospitalId={HospitalId}, BranchId={BranchId}, DoctorId={DoctorId}, PatientId={PatientId}.",
                hospitalId, dto.BranchId, dto.DoctorId, dto.PatientId);
            // Do not disclose database implementation details to clients.
            return StatusCode(500, new
            {
                message = "Appointment could not be saved. Check server logs for the database error."
            });
        }
        catch (Exception ex)
        {
            _logger?.LogError(
                ex,
                "Unexpected error while booking appointment. HospitalId={HospitalId}, BranchId={BranchId}, DoctorId={DoctorId}, PatientId={PatientId}.",
                hospitalId, dto.BranchId, dto.DoctorId, dto.PatientId);
            return StatusCode(500, new
            {
                message = "Unexpected appointment booking error. Check server logs."
            });
        }
    }

    // Read-only bridge to the existing hospital payment order / QR APIs.
    // No payment or appointment status is changed by this endpoint.
    [Authorize(Roles = "Admin,Receptionist")]
    [HttpGet("{appointmentId:int}/payment-context")]
    public async Task<IActionResult> GetPaymentContext(int appointmentId,
        System.Threading.CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var hospitalId = GetHospitalId();
        if (hospitalId <= 0) return Forbid();
        if (appointmentId <= 0) return BadRequest(new { message = "Valid appointment ID required." });

        var appointment = await _context.Appointments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == appointmentId && x.HospitalId == hospitalId, ct);
        if (appointment == null) return NotFound();
        if (User.IsInRole("Receptionist") &&
            (GetBranchId() is null or <= 0 || GetBranchId() != appointment.BranchId))
            return Forbid();

        var bills = await _context.Billings.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.AppointmentId == appointmentId &&
                x.BillingType == "OP")
            .Take(2).ToListAsync(ct);
        if (bills.Count == 0) return NotFound(new { message = "OP invoice not found." });
        if (bills.Count != 1) return Conflict(new { message = "Multiple OP invoices require review." });
        var bill = bills[0];
        if (bill.BranchId != appointment.BranchId || bill.PatientId != appointment.PatientId ||
            bill.DoctorId != appointment.DoctorId)
            return Conflict(new { message = "Appointment invoice mapping requires review." });

        return Ok(new
        {
            appointmentId = appointment.Id,
            billingId = bill.Id,
            branchId = bill.BranchId,
            tokenNumber = appointment.TokenNumber,
            transactionId = appointment.TransactionId,
            totalAmount = bill.TotalAmount,
            currency = "INR",
            appointmentPaymentStatus = appointment.PaymentStatus,
            billingStatus = bill.Status,
            paymentMode = appointment.PaymentMode,
            note = "Use the hospital payment APIs for verified payment and balance validation."
        });
    }

    // =====================================================
    // GET ALL APPOINTMENTS
    // =====================================================

    [HttpGet]
    public async Task<IActionResult>
        GetAll()
    {
        var hospitalId =
            GetHospitalId();

        var role =
            GetRole();

        var doctorId =
            GetDoctorId();

        var data =
            await _appointmentService
                .GetAllAsync(
                    hospitalId,
                    role == "Doctor" ? doctorId : null
                );

        return Ok(data);
    }

    // =====================================================
    // UPDATE STATUS
    // =====================================================


    [HttpPatch("{id}/status")]
    public async Task<IActionResult>
        UpdateStatus(
            int id,

            [FromQuery]
            string status)
    {
        var hospitalId =
            GetHospitalId();

        try
        {
            var updated =
                await _appointmentService
                    .UpdateStatusAsync(
                        id,
                        status,
                        hospitalId
                    );

            if (!updated)
            {
                return NotFound(new
                {
                    message = "Appointment not found"
                });
            }

            return Ok(new
            {
                message =
                    "Appointment status updated"
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
    }
    // =====================================================
    // UPLOAD APPOINTMENT DOCUMENT
    // =====================================================

    private static readonly HashSet<string> AllowedDocumentExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".jpg", ".jpeg", ".png", ".doc", ".docx"
        };

    private const long MaxDocumentSizeBytes = 10 * 1024 * 1024; // 10 MB

    [HttpPost("{appointmentId:int}/documents")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxDocumentSizeBytes)]
    public async Task<IActionResult> UploadDocument(
        int appointmentId,
        IFormFile file)
    {
        var hospitalId = GetHospitalId();

        var appointment =
            await _context.Appointments
                .FirstOrDefaultAsync(x =>
                    x.Id == appointmentId &&
                    x.HospitalId == hospitalId);

        if (appointment == null)
        {
            return NotFound("Appointment not found");
        }

        if (file == null || file.Length == 0)
        {
            return BadRequest("File required");
        }

        if (file.Length > MaxDocumentSizeBytes)
        {
            return BadRequest("File must be 10 MB or smaller");
        }

        var extension = Path.GetExtension(file.FileName);

        if (string.IsNullOrWhiteSpace(extension) ||
            !AllowedDocumentExtensions.Contains(extension))
        {
            return BadRequest(
                "Allowed file types: PDF, JPG, JPEG, PNG, DOC, DOCX");
        }

        var folder = Path.Combine("wwwroot", "documents");

        Directory.CreateDirectory(folder);

        var uniqueName = Guid.NewGuid() + extension.ToLowerInvariant();

        var filePath = Path.Combine(folder, uniqueName);

        await using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        var document =
            new AppointmentDocument
            {
                AppointmentId = appointmentId,

                FileName = Path.GetFileName(file.FileName),

                FilePath = "/documents/" + uniqueName,

                HospitalId = hospitalId
            };

        _context.AppointmentDocuments.Add(document);

        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = "Document uploaded"
        });
    }

    [HttpGet("{appointmentId:int}/documents")]
    public async Task<IActionResult>
GetDocuments(
    int appointmentId)
    {
        var hospitalId =
            GetHospitalId();

        var data =
            await _context
                .AppointmentDocuments

                .Where(x =>

                    x.AppointmentId ==
                    appointmentId &&

                    x.HospitalId ==
                    hospitalId)

                .ToListAsync();

        return Ok(data);
    }
    [HttpGet("chief-complaints")]
    public async Task<IActionResult> GetChiefComplaints()
    {
        var defaults = new List<string>
    {
        "Fever",
        "Cold and Cough",
        "Headache",
        "Stomach Pain",
        "Body Pains",
        "Diabetes Follow-up",
        "High Blood Pressure",
        "Chest Pain",
        "Breathing Difficulty",
        "General Checkup"
    };

        var dbData =
            await _context.ChiefComplaints
                .Select(x => x.Name)
                .ToListAsync();

        var result =
            defaults
                .Union(dbData)
                .OrderBy(x => x)
                .ToList();

        return Ok(result);
    }
    [HttpGet("branch/{branchId}")]
    public async Task<IActionResult>
    GetByBranch(int branchId)
    {
        var hospitalId = GetHospitalId();

        var data =
            await _appointmentService
                .GetByBranchAsync(
                    hospitalId,
                    branchId
                );

        return Ok(data);
    }
    [Authorize(Roles = "Admin,Receptionist")]

    [HttpGet("online")]

    public async Task<IActionResult> GetOnlineAppointments()

    {
        var hospitalId = GetHospitalId();
        var role = GetRole();
        var branchClaim = User.Claims.FirstOrDefault(x => x.Type == "BranchId")?.Value;
        int? userBranchId = int.TryParse(branchClaim, out var parsedBranchId)
            ? parsedBranchId
            : null;

        var appointments = await _context.Appointments

            .Include(x => x.Patient)

            .Include(x => x.Doctor)

            .Include(x => x.Branch)

            .Where(x =>
                x.BookingType == "Online" &&
                x.HospitalId == hospitalId &&
                (role != "Receptionist" || !userBranchId.HasValue || x.BranchId == userBranchId))

            .OrderByDescending(x => x.Date)

            .ThenBy(x => x.StartTime)

            .Select(x => new AppointmentResponseDto

            {

                Id = x.Id,

                HospitalId = x.HospitalId,

                BranchId = x.BranchId,

                BranchName = x.Branch != null ? x.Branch.Name : null,

                DoctorId = x.DoctorId,

                PatientId = x.PatientId,

                TokenNumber = x.TokenNumber,

                PatientName = x.Patient.Name,

                PatientCode = x.Patient.PatientCode,

                Age = x.Patient.Age,

                Gender = x.Patient.Gender,

                Phone = x.Patient.Phone,

                BloodGroup = x.Patient.BloodGroup,

                DoctorName = x.Doctor.Name,

                DoctorSpecialization = x.Doctor.Specialization,

                Date = x.Date,

                Time = DateTime.Today
                 .Add(x.StartTime)
                 .ToString("hh:mm tt"),

                ChiefComplaints = x.ChiefComplaints,

                BloodPressure = x.BloodPressure,

                SugarLevel = x.SugarLevel,

                Temperature = x.Temperature,

                Weight = x.Weight,

                PulseRate = x.PulseRate,

                RespiratoryRate = x.RespiratoryRate,

                ConsultationFee = x.ConsultationFee,

                PaymentMode = x.PaymentMode,

                PaymentStatus = x.PaymentStatus,

                BookingType = x.BookingType,

                Status = x.Status

            })

            .ToListAsync();

        return Ok(appointments);

    }
    [Authorize(Roles = "Admin,Receptionist")]

    [HttpGet("offline")]

    public async Task<IActionResult> GetOfflineAppointments()

    {
        var hospitalId = GetHospitalId();
        var role = GetRole();
        var branchClaim = User.Claims.FirstOrDefault(x => x.Type == "BranchId")?.Value;
        int? userBranchId = int.TryParse(branchClaim, out var parsedBranchId)
            ? parsedBranchId
            : null;

        var appointments = await _context.Appointments

            .Include(x => x.Patient)

            .Include(x => x.Doctor)

            .Include(x => x.Branch)

            .Where(x =>
                x.BookingType == "Offline" &&
                x.HospitalId == hospitalId &&
                (role != "Receptionist" || !userBranchId.HasValue || x.BranchId == userBranchId))

            .OrderByDescending(x => x.Date)

            .ThenBy(x => x.StartTime)

            .Select(x => new AppointmentResponseDto

            {

                Id = x.Id,

                HospitalId = x.HospitalId,

                BranchId = x.BranchId,

                BranchName = x.Branch != null ? x.Branch.Name : null,

                DoctorId = x.DoctorId,

                PatientId = x.PatientId,

                TokenNumber = x.TokenNumber,

                PatientName = x.Patient.Name,

                PatientCode = x.Patient.PatientCode,

                Age = x.Patient.Age,

                Gender = x.Patient.Gender,

                Phone = x.Patient.Phone,

                BloodGroup = x.Patient.BloodGroup,

                DoctorName = x.Doctor.Name,

                DoctorSpecialization = x.Doctor.Specialization,

                Date = x.Date,

                Time = DateTime.Today
                  .Add(x.StartTime)
                  .ToString("hh:mm tt"),

                ChiefComplaints = x.ChiefComplaints,

                BloodPressure = x.BloodPressure,

                SugarLevel = x.SugarLevel,

                Temperature = x.Temperature,

                Weight = x.Weight,

                PulseRate = x.PulseRate,

                RespiratoryRate = x.RespiratoryRate,

                ConsultationFee = x.ConsultationFee,

                PaymentMode = x.PaymentMode,

                PaymentStatus = x.PaymentStatus,

                BookingType = x.BookingType,

                Status = x.Status

            })

            .ToListAsync();

        return Ok(appointments);

    }



    // =====================================================
    // RECEPTIONIST: ADD OR UPDATE VITALS FOR ONLINE BOOKING
    // =====================================================

    [Authorize(Roles = "Admin,Receptionist")]
    [HttpPut("online/{appointmentId:int}/vitals")]
    public async Task<IActionResult> UpsertOnlineAppointmentVitals(
        int appointmentId,
        [FromBody] UpsertPatientVitalsDto dto)
    {
        var hospitalId = GetHospitalId();
        var role = GetRole();
        var branchClaim = User.Claims.FirstOrDefault(x => x.Type == "BranchId")?.Value;
        int? userBranchId = int.TryParse(branchClaim, out var parsedBranchId)
            ? parsedBranchId
            : null;

        var appointment = await _context.Appointments
            .Include(x => x.Patient)
            .Include(x => x.Branch)
            .FirstOrDefaultAsync(x =>
                x.Id == appointmentId &&
                x.HospitalId == hospitalId &&
                x.BookingType == "Online");

        if (appointment == null)
        {
            return NotFound(new
            {
                message = "Online appointment not found in your hospital"
            });
        }

        if (role == "Receptionist" &&
            userBranchId.HasValue &&
            appointment.BranchId != userBranchId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "You can add vitals only for appointments in your assigned branch"
            });
        }

        var vitals = await _context.PatientVitals
            .FirstOrDefaultAsync(x =>
                x.AppointmentId == appointmentId &&
                x.HospitalId == hospitalId);

        if (vitals == null)
        {
            vitals = new PatientVitals
            {
                AppointmentId = appointment.Id,
                PatientId = appointment.PatientId,
                HospitalId = hospitalId,
                CreatedAt = DateTime.UtcNow
            };

            _context.PatientVitals.Add(vitals);
        }

        vitals.Symptoms = dto.Symptoms ?? string.Empty;
        vitals.BloodPressure = dto.BloodPressure ?? string.Empty;
        vitals.SugarLevel = dto.SugarLevel ?? string.Empty;
        vitals.Temperature = dto.Temperature ?? string.Empty;
        vitals.Weight = dto.Weight ?? string.Empty;
        vitals.PulseRate = dto.PulseRate ?? string.Empty;
        vitals.RespiratoryRate = dto.RespiratoryRate ?? string.Empty;
        vitals.CreatedAt = DateTime.UtcNow;

        // Keep the appointment response backward-compatible for the current UI.
        appointment.ChiefComplaints = string.IsNullOrWhiteSpace(dto.Symptoms)
            ? appointment.ChiefComplaints
            : dto.Symptoms;
        appointment.BloodPressure = dto.BloodPressure;
        appointment.SugarLevel = dto.SugarLevel;
        appointment.Temperature = dto.Temperature;
        appointment.Weight = dto.Weight;
        appointment.PulseRate = dto.PulseRate;
        appointment.RespiratoryRate = dto.RespiratoryRate;

        var userIdClaim = User.Claims.FirstOrDefault(x =>
            x.Type == System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var userName = User.Claims.FirstOrDefault(x =>
            x.Type == System.Security.Claims.ClaimTypes.Name)?.Value
            ?? User.Identity?.Name
            ?? role;

        if (int.TryParse(userIdClaim, out var userId))
        {
            _context.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
                UserName = userName ?? role,
                Role = role,
                ClinicId = hospitalId,
                BranchId = appointment.BranchId,
                Action = "Update Patient Vitals",
                SystemAction = $"Vitals recorded for appointment {appointment.Id} and patient {appointment.Patient.Name}",
                IsLoginActivity = false,
                IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Browser = Request.Headers.UserAgent.ToString(),
                Timestamp = DateTime.UtcNow,
                LoginTime = DateTime.UtcNow
            });
        }

        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = "Patient vitals saved successfully",
            appointmentId = appointment.Id,
            patientId = appointment.PatientId,
            patientName = appointment.Patient.Name,
            branchId = appointment.BranchId,
            branchName = appointment.Branch != null ? appointment.Branch.Name : null,
            vitals = new
            {
                vitals.Symptoms,
                vitals.BloodPressure,
                vitals.SugarLevel,
                vitals.Temperature,
                vitals.Weight,
                vitals.PulseRate,
                vitals.RespiratoryRate,
                recordedAt = vitals.CreatedAt
            }
        });
    }

    [Authorize(Roles = "Admin,Receptionist,Doctor")]
    [HttpGet("{appointmentId:int}/vitals")]
    public async Task<IActionResult> GetAppointmentVitals(int appointmentId)
    {
        var hospitalId = GetHospitalId();
        var role = GetRole();
        var doctorId = GetDoctorId();
        var branchClaim = User.Claims.FirstOrDefault(x => x.Type == "BranchId")?.Value;
        int? userBranchId = int.TryParse(branchClaim, out var parsedBranchId)
            ? parsedBranchId
            : null;

        var appointment = await _context.Appointments
            .AsNoTracking()
            .Include(x => x.Patient)
            .Include(x => x.Branch)
            .FirstOrDefaultAsync(x =>
                x.Id == appointmentId &&
                x.HospitalId == hospitalId);

        if (appointment == null)
            return NotFound(new { message = "Appointment not found" });

        if (role == "Doctor" && appointment.DoctorId != doctorId)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "This appointment is not assigned to you" });

        if (role == "Receptionist" && userBranchId.HasValue && appointment.BranchId != userBranchId)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "This appointment belongs to another branch" });

        var vitals = await _context.PatientVitals
            .AsNoTracking()
            .Where(x => x.AppointmentId == appointmentId && x.HospitalId == hospitalId)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync();

        return Ok(new
        {
            appointmentId = appointment.Id,
            patientId = appointment.PatientId,
            patientName = appointment.Patient.Name,
            patientCode = appointment.Patient.PatientCode,
            bookingType = appointment.BookingType,
            branchId = appointment.BranchId,
            branchName = appointment.Branch != null ? appointment.Branch.Name : null,
            symptoms = vitals?.Symptoms ?? appointment.ChiefComplaints,
            bloodPressure = vitals?.BloodPressure ?? appointment.BloodPressure,
            sugarLevel = vitals?.SugarLevel ?? appointment.SugarLevel,
            temperature = vitals?.Temperature ?? appointment.Temperature,
            weight = vitals?.Weight ?? appointment.Weight,
            pulseRate = vitals?.PulseRate ?? appointment.PulseRate,
            respiratoryRate = vitals?.RespiratoryRate ?? appointment.RespiratoryRate,
            recordedAt = vitals?.CreatedAt
        });
    }

}