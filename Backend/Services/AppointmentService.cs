using AuthDemo.Data;
using AuthDemo.DTOs;
using AuthDemo.Helpers;
using AuthDemo.Models;
using AuthDemo.Services.Interfaces;

using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Data;

namespace AuthDemo.Services;

public class AppointmentService : IAppointmentService
{
    private readonly AppDbContext _context;
    private readonly EmailHelper _emailHelper;
    private readonly ILogger<AppointmentService> _logger;


    public AppointmentService(
        AppDbContext context,
        EmailHelper emailHelper,
        ILogger<AppointmentService> logger)
    {
        _context = context;
        _emailHelper = emailHelper;
        _logger = logger;
    }


    // =====================================================
    // PARSE 12-HOUR TIME (09:00 AM / 08:00 PM)
    // =====================================================

    private static bool TryParse12HourTime(
        string? input,
        out TimeSpan time)
    {
        time = default;

        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var acceptedFormats = new[]
        {
            "hh:mm tt",
            "h:mm tt"
        };

        var success = DateTime.TryParseExact(
            input.Trim(),
            acceptedFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces,
            out var parsedDateTime);

        if (!success)
        {
            return false;
        }

        time = parsedDateTime.TimeOfDay;
        return true;
    }



    // =====================================================
    // CREATE APPOINTMENT
    // =====================================================

    public async Task<AppointmentBookingResult> CreateAsync(
        BookSlotDto dto,
        int hospitalId)
    {
        if (hospitalId <= 0 || dto == null || dto.BranchId is null or <= 0 ||
            dto.DoctorId <= 0 || dto.PatientId <= 0 || dto.Date == default)
            throw new ArgumentException("Valid hospital, branch, doctor, patient and date are required.");

        if (!TryParse12HourTime(
                dto.StartTime,
                out var appointmentStartTime))
        {
            throw new ArgumentException(
                "Invalid StartTime. Use 12-hour format like 09:00 AM or 08:00 PM.");
        }

        var doctor =
            await _context.Doctors
                .FirstOrDefaultAsync(x =>
                    x.Id == dto.DoctorId &&
                    x.HospitalId == hospitalId);

        if (doctor == null)
        {
            throw new ArgumentException("Doctor not found");
        }

        if (!doctor.IsActive)
        {
            throw new InvalidOperationException("Doctor is inactive");
        }

        // A doctor may have one primary branch in Doctors.BranchId and
        // additional active branch assignments in DoctorBranches.
        var doctorAssignedToBranch =
            doctor.BranchId == dto.BranchId ||
            await _context.DoctorBranches.AnyAsync(x =>
                x.DoctorId == doctor.Id &&
                x.BranchId == dto.BranchId &&
                x.HospitalId == hospitalId &&
                x.IsActive);

        if (!doctorAssignedToBranch)
        {
            throw new InvalidOperationException(
                "Doctor is not assigned to the selected branch");
        }



        // =========================================
        // PAYMENT VALIDATION
        // =========================================

        var paymentMode = dto.PaymentMode?.Trim();
        var isCashfree = string.Equals(paymentMode, "Cashfree", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(paymentMode, "Online", StringComparison.OrdinalIgnoreCase);
        decimal opAmount;
        if (isCashfree)
        {
            if (!string.Equals(dto.PaymentStatus, "Pending", StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrWhiteSpace(dto.TransactionId))
                throw new ArgumentException("Cashfree appointments must start Pending without a transaction ID.");

            // The consultation price is server-owned, not a client payment claim.
            opAmount = doctor.Fees;
            if (opAmount <= 0m || decimal.Round(opAmount, 2) != opAmount)
                throw new InvalidOperationException("Doctor consultation fee is invalid.");
            if (dto.PaidAmount != opAmount)
                throw new ArgumentException("Consultation fee changed. Refresh the doctor's fee before booking.");
            paymentMode = "Cashfree";
        }
        else
        {
            if (paymentMode is not ("Cash" or "Card" or "UPI"))
                throw new ArgumentException("Supported payment modes: Cash, Card, UPI, Cashfree or Online.");
            if (dto.PaymentStatus != "Paid")
                throw new ArgumentException("Manual consultation payment must be recorded as Paid.");
            // Preserve the existing manual payment amount behavior.
            opAmount = dto.PaidAmount > 0m ? dto.PaidAmount : doctor.Fees;
            if (opAmount <= 0m || decimal.Round(opAmount, 2) != opAmount)
                throw new ArgumentException("Consultation amount must be positive with at most two decimals.");
        }

        var patient =
            await _context.Patients
            .FirstOrDefaultAsync(x =>
                x.Id == dto.PatientId &&
                x.HospitalId == hospitalId);



        if (patient == null)
            throw new ArgumentException("Patient not found");



        var branch =
            await _context.Branches
            .FirstOrDefaultAsync(x =>
                x.Id == dto.BranchId &&
                x.HospitalId == hospitalId &&
                x.IsActive);



        if (branch == null)
            throw new ArgumentException("Invalid branch");

        // Serialize bookings for the entire clinic, across all branches.
        // Every appointment-writing path must acquire this same Hospital row lock
        // to guarantee the daily limit under concurrent requests.
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable);

        var lockedHospitalId = await _context.Hospitals
            .FromSqlInterpolated($"SELECT * FROM [Hospitals] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {hospitalId}")
            .AsNoTracking()
            .Select(x => x.Id)
            .FirstOrDefaultAsync();
        if (lockedHospitalId == 0)
            throw new InvalidOperationException("Clinic not found.");

        // Resolve the merchant environment from persisted hospital settings.
        // Booking is not payment confirmation: both Test and Live bookings
        // remain unpaid until the shared allocator verifies the payment and
        // enforces financial database isolation.
        if (isCashfree)
        {
            var merchant = await _context.HospitalMerchantSettings.AsNoTracking()
                .SingleOrDefaultAsync(x => x.HospitalId == hospitalId);

            if (merchant == null || merchant.Provider != "Cashfree" ||
                !merchant.IsEnabled || !merchant.IsCredentialVerified ||
                !PaymentModePolicy.IsValidMode(merchant.Mode))
                throw new InvalidOperationException(
                    "Hospital Cashfree merchant is not eligible for online payments.");

            var credential = await _context.CashfreeMerchantCredentials.AsNoTracking()
                .SingleOrDefaultAsync(x => x.HospitalId == hospitalId &&
                    x.MerchantType == CashfreeMerchantCredential.MerchantTypeHospital &&
                    x.Mode == merchant.Mode && x.IsActive && x.IsVerified &&
                    x.RetiredAt == null);

            if (credential == null ||
                !credential.CanUseForNewPayments(
                    CashfreeMerchantCredential.MerchantTypeHospital, hospitalId, merchant.Mode))
                throw new InvalidOperationException(
                    "Verified hospital Cashfree credentials are required.");
        }

        var nowUtc = DateTime.UtcNow;
        var subscription = await _context.ClinicSubscriptions
            .AsNoTracking()
            .Where(x => x.HospitalId == hospitalId &&
                        x.Status == "Active" &&
                        x.StartDate <= nowUtc && x.EndDate > nowUtc &&
                        x.SupersededAt == null)
            .OrderByDescending(x => x.StartDate)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        if (subscription == null)
            throw new InvalidOperationException("An active clinic subscription is required to book appointments.");

        if (subscription.PurchasedDailyAppointmentLimit <= 0)
            throw new InvalidOperationException("Clinic subscription has no valid daily appointment limit.");

        // Appointment.Date is the scheduled date, not the date of booking.
        // Include all operational statuses (Waiting, Called, InProgress,
        // InConsultation, PrescriptionAdded, Completed and NoShow).
        // Only cancelled appointments release a daily quota slot.
        var targetDate = dto.Date.Date;
        var nextDate = targetDate.AddDays(1);
        var clinicDayCount = await _context.Appointments.CountAsync(x =>
            x.HospitalId == hospitalId &&
            x.Date >= targetDate && x.Date < nextDate &&
            x.Status != "Cancelled");

        if (clinicDayCount >= subscription.PurchasedDailyAppointmentLimit)
            throw new InvalidOperationException(
                $"Clinic daily appointment limit reached for {targetDate:yyyy-MM-dd}. " +
                $"Limit: {subscription.PurchasedDailyAppointmentLimit}, booked: {clinicDayCount}.");

        // =================================================
        // EFFECTIVE SCHEDULE VALIDATION
        // Base schedule + leave/time-change/branch-shift overrides.
        // This prevents receptionist/admin from booking a slot after the
        // doctor has moved to another branch or marked leave.
        // =================================================
        var scheduleSetting = await _context.ScheduleSettings
            .AsNoTracking()
            .Where(x => x.HospitalId == hospitalId)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        var slotDuration = scheduleSetting?.SlotDuration ?? 30;
        if (slotDuration <= 0) slotDuration = 30;

        var availability = await ScheduleAvailabilityHelper.ValidateBookableSlotAsync(
            _context,
            hospitalId,
            dto.DoctorId,
            (int)dto.BranchId,
            dto.Date.Date,
            appointmentStartTime,
            slotDuration);

        if (!availability.ok)
            throw new InvalidOperationException(availability.message);


        var alreadyBooked =
            await _context.Appointments
            .AnyAsync(x =>
                x.HospitalId == hospitalId &&
                x.DoctorId == dto.DoctorId &&
                x.Date.Date == dto.Date.Date &&
                x.StartTime == appointmentStartTime &&
                x.Status != "Cancelled");



        if (alreadyBooked)
            throw new InvalidOperationException("Slot already booked");



        // =================================================
        // GENERATE DAILY TOKEN NUMBER
        // =================================================

        var todayTokenCount = await _context.Appointments
            .CountAsync(x =>
                x.HospitalId == hospitalId &&
                x.Date >= targetDate && x.Date < nextDate);

        var tokenNumber = $"TKN{(todayTokenCount + 1):D3}";



        var appointment = new Appointment
        {
            HospitalId = hospitalId,

            BranchId = dto.BranchId,

            DoctorId = dto.DoctorId,

            PatientId = dto.PatientId,


            Date = dto.Date,

            StartTime = appointmentStartTime,


            TokenNumber = tokenNumber,
            BookingType = "Offline",

            ConsultationFee = opAmount,
            PaymentMode = paymentMode,
            PaymentStatus = isCashfree ? "Pending" : "Paid",
            PaymentDate = isCashfree ? (DateTime?)null : DateTime.UtcNow,
            TransactionId = isCashfree || paymentMode == "Cash" ? null : dto.TransactionId,

            ChiefComplaints = dto.ChiefComplaints,

            BloodPressure = dto.BloodPressure,

            SugarLevel = dto.SugarLevel,

            Temperature = dto.Temperature,

            Weight = dto.Weight,

            PulseRate = dto.PulseRate,

            RespiratoryRate = dto.RespiratoryRate,


            Status = "Waiting"
        };


        // Appointment, OP billing and quota check share one transaction.
        // Billings remain the source of truth for OP revenue.
        Billing opBill;

        try
        {
            _context.Appointments.Add(appointment);
            await _context.SaveChangesAsync();

            // Create exactly one OP invoice in the same booking transaction.
            // Cashfree payment allocation will mark this bill paid after verification.
            opBill = new Billing
            {
                AppointmentId = appointment.Id,
                PatientId = appointment.PatientId,
                DoctorId = appointment.DoctorId,
                HospitalId = hospitalId,
                BranchId = appointment.BranchId,
                BillingType = "OP",
                ConsultationCharge = opAmount,
                LabCharge = 0,
                MedicineCharge = 0,
                SubTotal = opAmount,
                Discount = 0,
                TaxableAmount = opAmount,
                GstPercentage = 0,
                GstAmount = 0,
                TaxType = "None",
                TotalAmount = opAmount,
                PaymentMode = paymentMode!,
                Status = isCashfree ? "Pending" : "Paid",
                CreatedAt = DateTime.UtcNow
            };

            _context.Billings.Add(opBill);
            await _context.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }


        // The appointment and OP bill have already been committed.
        // Email is a best-effort notification: an SMTP failure must not
        // report a failed booking or encourage a duplicate retry.
        // Do not send a paid-booking confirmation for an unpaid Cashfree booking.
        // Verified online payment emails belong to the post-allocation delivery flow.
        if (!isCashfree && appointment.PaymentStatus == "Paid" &&
            !string.IsNullOrWhiteSpace(patient.Email))
        {
            try
            {
                var hospital = await _context.Hospitals
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == hospitalId);

                await _emailHelper.SendAppointmentConfirmation(
                    patient.Email,
                    patient.Name,
                    hospital?.Name ?? "Clinic",
                    string.IsNullOrWhiteSpace(doctor.Name) ? "Not specified" : doctor.Name,
                    appointment.TokenNumber,
                    appointment.Date,
                    appointment.StartTime);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Appointment {AppointmentId} was saved but confirmation email failed for hospital {HospitalId}.",
                    appointment.Id, hospitalId);
            }
        }

        return new AppointmentBookingResult(
            appointment.Id,
            opBill.Id,
            appointment.BranchId,
            appointment.TokenNumber,
            appointment.ConsultationFee,
            appointment.PaymentMode ?? paymentMode!,
            appointment.PaymentStatus);

    }




    // =====================================================
    // GET ALL APPOINTMENTS
    // =====================================================

    public async Task<List<AppointmentResponseDto>>
        GetAllAsync(int hospitalId, int? doctorId = null)
    {

        return await _context.Appointments
        .AsNoTracking()
        .Where(x =>
            x.HospitalId == hospitalId &&
            (!doctorId.HasValue || x.DoctorId == doctorId.Value))

        .OrderByDescending(x =>
            x.Id)


        .Select(x => new AppointmentResponseDto
        {

            Id = x.Id,


            DoctorId = x.DoctorId,

            PatientId = x.PatientId,


            TokenNumber = x.TokenNumber,


            Date = x.Date,


            Time =
               x.Date.Date
              .Add(x.StartTime)
              .ToString("hh:mm tt"),
            BookingType = x.BookingType,



            Status = x.Status,



            PatientName =
                x.Patient.Name,


            PatientCode =
                x.Patient.PatientCode,


            Age =
                x.Patient.Age,


            Gender =
                x.Patient.Gender,


            Phone =
                x.Patient.Phone,


            BloodGroup =
                x.Patient.BloodGroup,



            DoctorName =
                x.Doctor.Name,


            DoctorSpecialization =
                x.Doctor.Specialization,



            BranchId =
                x.BranchId,


            BranchName =
                x.Branch != null
                ? x.Branch.Name
                : null,


            HospitalId =
                x.HospitalId,



            ConsultationFee =
                x.ConsultationFee,


            PaymentMode =
                x.PaymentMode,


            PaymentStatus =
                x.PaymentStatus,


            ChiefComplaints =
                x.ChiefComplaints,


            BloodPressure =
                x.BloodPressure,


            SugarLevel =
                x.SugarLevel,


            Temperature =
                x.Temperature,


            Weight =
                x.Weight,


            PulseRate =
                x.PulseRate,


            RespiratoryRate =
                x.RespiratoryRate


        })

        .ToListAsync();

    }





    // =====================================================
    // GET APPOINTMENTS BY BRANCH AND DOCTOR
    // =====================================================

    public async Task<List<AppointmentResponseDto>>
        GetByBranchAsync(
            int hospitalId,
            int branchId)
    {

        return await _context.Appointments

            .Where(x =>
                x.HospitalId == hospitalId &&
                x.BranchId == branchId)

            .OrderBy(x =>
                x.Date)

            .Select(x => new AppointmentResponseDto
            {

                Id = x.Id,


                BranchId = x.BranchId,

                HospitalId = x.HospitalId,


                DoctorId = x.DoctorId,

                PatientId = x.PatientId,


                TokenNumber =
                    x.TokenNumber,


                Date =
                    x.Date,


                Time =
                    x.Date.Date
                   .Add(x.StartTime)
                   .ToString("hh:mm tt"),


                Status =
                    x.Status,


                PatientName =
                    x.Patient.Name,


                DoctorName =
                    x.Doctor.Name,


                ConsultationFee =
                    x.ConsultationFee,


                PaymentMode =
                    x.PaymentMode,


                PaymentStatus =
                    x.PaymentStatus


            })

            .ToListAsync();

    }





    // =====================================================
    // UPDATE STATUS
    // =====================================================

    public async Task<bool>
        UpdateStatusAsync(
            int id,
            string status,
            int hospitalId)
    {

        var appointment =
            await _context.Appointments
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.HospitalId == hospitalId);



        if (appointment == null)
            return false;



        var canonicalStatus = (status ?? string.Empty).Trim().ToLowerInvariant().Replace(" ", "") switch
        {
            "waiting" => "Waiting",
            "called" => "Called",
            "inprogress" => "InProgress",
            "inconsultation" => "InConsultation",
            "prescriptionadded" => "PrescriptionAdded",
            "completed" => "Completed",
            "cancelled" => "Cancelled",
            "canceled" => "Cancelled",
            "noshow" => "NoShow",
            _ => null
        };

        if (canonicalStatus == null)
            throw new InvalidOperationException("Invalid appointment status");

        // Unpaid gateway bookings cannot advance into clinical treatment.
        // Do not release invoice reservations or change payment status here.
        var requiresGatewayPayment =
            string.Equals(appointment.PaymentMode, "Cashfree", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(appointment.PaymentMode, "Online", StringComparison.OrdinalIgnoreCase);

        if (requiresGatewayPayment &&
            !string.Equals(appointment.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) &&
            canonicalStatus is not ("Waiting" or "Cancelled" or "NoShow"))
            throw new InvalidOperationException("Verify the consultation payment before advancing the appointment.");

        appointment.Status = canonicalStatus;


        await _context.SaveChangesAsync();


        return true;

    }

}