using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Data;
using System.Security.Claims;

using AuthDemo.Data;

using AuthDemo.DTOs;

using AuthDemo.Helpers;

using AuthDemo.Models;

using Microsoft.AspNetCore.Authorization;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AuthDemo.Controllers;

[ApiController]

[Route("api/patient-portal")]

public class PatientPortalController : ControllerBase

{

    private readonly AppDbContext _context;

    private readonly JwtHelper _jwtHelper;

    public PatientPortalController(AppDbContext context, JwtHelper jwtHelper)

    {

        _context = context;

        _jwtHelper = jwtHelper;

    }

    // =====================================================

    // Helpers

    // =====================================================

    private string GetEmail()

    {

        return User.Claims.FirstOrDefault(x => x.Type == "email")?.Value

               ?? User.Claims.FirstOrDefault(x => x.Type == ClaimTypes.Email)?.Value

               ?? string.Empty;

    }

    private int GetHospitalId()

    {

        var value = User.Claims.FirstOrDefault(x => x.Type == "HospitalId")?.Value;

        return int.TryParse(value, out var hospitalId) ? hospitalId : 0;

    }

    private static string BuildName(string? firstName, string? lastName)

    {

        return string.Join(" ", new[] { firstName, lastName }

            .Where(x => !string.IsNullOrWhiteSpace(x)))

            .Trim();

    }

    private static int CalculateAge(DateTime? dob)

    {

        if (dob == null)

        {

            return 0;

        }

        var age = DateTime.Today.Year - dob.Value.Year;

        if (dob.Value.Date > DateTime.Today.AddYears(-age))

        {

            age--;

        }

        return age < 0 ? 0 : age;

    }

    private static readonly string[] AllowedBloodGroups =
    {
        "A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-"
    };

    private static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    private static string? NormalizeMobile(string? mobile) =>
        string.IsNullOrWhiteSpace(mobile) ? null : mobile.Trim();

    private static string? NormalizeBloodGroup(string? bloodGroup)
    {
        if (string.IsNullOrWhiteSpace(bloodGroup))
        {
            return null;
        }

        var trimmed = bloodGroup.Trim().ToUpperInvariant();
        return AllowedBloodGroups.FirstOrDefault(x =>
            string.Equals(x, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsValidGmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) &&
        new EmailAddressAttribute().IsValid(email) &&
        email.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidIndianMobile(string? mobile) =>
        !string.IsNullOrWhiteSpace(mobile) &&
        mobile.Length == 10 &&
        mobile.All(char.IsDigit) &&
        "6789".Contains(mobile[0]) &&
        mobile.Distinct().Count() > 1;

    private async Task<bool> HasPatientClinicalOrFinancialActivityAsync(int patientId) =>
        await _context.Appointments.AnyAsync(x => x.PatientId == patientId) ||
        await _context.MedicalHistories.AnyAsync(x => x.PatientId == patientId) ||
        await _context.Prescriptions.AnyAsync(x => x.PatientId == patientId) ||
        await _context.Billings.AnyAsync(x => x.PatientId == patientId) ||
        await _context.LabOrders.AnyAsync(x => x.PatientId == patientId) ||
        await _context.PatientVitals.AnyAsync(x => x.PatientId == patientId) ||
        await _context.Payments.AnyAsync(x => x.PatientId == patientId) ||
        await _context.PatientAppointmentPayments.AnyAsync(x => x.PatientId == patientId) ||
        await _context.Notifications.AnyAsync(x => x.PatientId == patientId);

    private async Task<bool> IsMobileUsedByClinicOrStaffAsync(string mobile) =>
        await _context.Users.AnyAsync(x => x.MobileNumber == mobile) ||
        await _context.Doctors.AnyAsync(x => x.Phone == mobile) ||
        await _context.Receptionists.AnyAsync(x => x.Phone == mobile) ||
        await _context.Hospitals.AnyAsync(x => x.Phone == mobile) ||
        await _context.Branches.AnyAsync(x => x.Phone == mobile);

    private async Task<string> GenerateUniquePatientCodeAsync()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var candidate = $"P-{Random.Shared.Next(10000, 99999)}";
            if (!await _context.Patients.AnyAsync(x => x.PatientCode == candidate))
            {
                return candidate;
            }
        }

        return $"P-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    }

    private async Task<bool> HasBlockingPatientConflictAsync(IQueryable<Patient> candidates)
    {
        var list = await candidates
            .AsNoTracking()
            .Select(x => new { x.Id, x.EmergencyContactName, x.EmergencyContactPhone })
            .ToListAsync();

        foreach (var candidate in list)
        {
            if (!string.IsNullOrWhiteSpace(candidate.EmergencyContactName) ||
                !string.IsNullOrWhiteSpace(candidate.EmergencyContactPhone) ||
                await HasPatientClinicalOrFinancialActivityAsync(candidate.Id))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<Patient?> GetLoggedInPatient(bool includeHospital = false)
    {
        var email = NormalizeEmail(GetEmail());
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        IQueryable<Patient> query = includeHospital
            ? _context.Patients.Include(x => x.Hospital)
            : _context.Patients;

        var hospitalId = GetHospitalId();
        if (hospitalId > 0)
        {
            var hospitalPatient = await query.FirstOrDefaultAsync(x =>
                x.HospitalId == hospitalId &&
                x.Email != null &&
                x.Email.ToLower() == email);
            if (hospitalPatient != null)
            {
                return hospitalPatient;
            }
        }

        return await query.FirstOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == email);
    }

    private static bool TryParse12HourTime(string? input, out TimeSpan time)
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

        if (!DateTime.TryParseExact(
                input.Trim(),
                acceptedFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out var parsedDateTime))
        {
            return false;
        }

        time = parsedDateTime.TimeOfDay;
        return true;
    }

    // All appointment writers must lock the same hospital row inside a MySQL
    // transaction before checking the shared clinic quota.
    private async Task<bool> LockClinicForBookingAsync(int hospitalId)
    {
        var locked = await _context.Hospitals
            .FromSqlInterpolated($"SELECT * FROM Hospitals WHERE Id = {hospitalId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync();
        return locked.Any(x => x.Id == hospitalId);
    }

    private async Task<(int Limit, int Count, string? Error)> GetDailyCapacityAsync(
        int hospitalId, DateTime appointmentDate)
    {
        var now = DateTime.UtcNow;
        var subscription = await _context.ClinicSubscriptions.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.Status == "Active" &&
                        x.StartDate <= now && x.EndDate > now && x.SupersededAt == null)
            .OrderByDescending(x => x.StartDate)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        if (subscription == null)
            return (0, 0, "An active clinic subscription is required to book or reschedule appointments.");

        var limit = subscription.PurchasedDailyAppointmentLimit;
        if (limit <= 0)
            return (limit, 0, "Clinic subscription has no valid daily appointment limit.");

        var day = appointmentDate.Date;
        var nextDay = day.AddDays(1);
        var count = await _context.Appointments.CountAsync(x =>
            x.HospitalId == hospitalId && x.Date >= day && x.Date < nextDay &&
            x.Status != "Cancelled");

        return (limit, count, null);
    }

    private async Task CreateNotification(int patientId, string title, string message)

    {

        _context.Notifications.Add(new Notification

        {

            PatientId = patientId,

            Title = title,

            Message = message,

            IsRead = false,

            IsSent = true,

            CreatedAt = DateTime.UtcNow

        });

        await _context.SaveChangesAsync();

    }

    private static int ParseTokenSequence(string? tokenNumber)
    {
        if (string.IsNullOrWhiteSpace(tokenNumber))
        {
            return int.MaxValue;
        }

        var digits = new string(tokenNumber.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var sequence) ? sequence : int.MaxValue;
    }

    private static string NormalizeQueueStatus(string? status)
    {
        return status?.Trim().ToLowerInvariant() switch
        {
            "inprogress" or "in consultation" or "inconsultation" => "InConsultation",
            "completed" or "prescriptionadded" => "Completed",
            "called" => "Called",
            "cancelled" => "Cancelled",
            "noshow" or "no show" => "NoShow",
            _ => "Waiting"
        };
    }

    // =====================================================

    // 1. Login / Registration

    // =====================================================

    [AllowAnonymous]
    [EnableRateLimiting("patient-registration")]
    [HttpPost("check-availability")]
    public async Task<IActionResult> CheckAvailability([FromBody] PatientPortalAvailabilityCheckDto? dto)
    {
        var email = NormalizeEmail(dto?.Email);
        var mobile = NormalizeMobile(dto?.MobileNumber);

        var emailExists = !string.IsNullOrWhiteSpace(email) && (
            await _context.Users.AnyAsync(x => x.Email != null && x.Email.ToLower() == email) ||
            await HasBlockingPatientConflictAsync(
                _context.Patients.Where(x => x.Email != null && x.Email.ToLower() == email)));

        var mobileExists = !string.IsNullOrWhiteSpace(mobile) && (
            await IsMobileUsedByClinicOrStaffAsync(mobile) ||
            await HasBlockingPatientConflictAsync(
                _context.Patients.Where(x => x.Phone == mobile)));

        var message = mobileExists
            ? "Mobile number already exists."
            : emailExists
                ? "Email address already exists."
                : null;

        return Ok(new
        {
            available = !emailExists && !mobileExists,
            emailExists,
            mobileExists,
            field = mobileExists ? "mobile" : emailExists ? "email" : null,
            message
        });
    }

    [AllowAnonymous]
    [EnableRateLimiting("patient-registration")]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] PatientPortalRegisterDto? dto)
    {
        if (dto == null)
        {
            return BadRequest(new
            {
                message = "Registration details are required."
            });
        }

        var firstName = dto.FirstName?.Trim();
        var lastName = dto.LastName?.Trim();
        var mobile = NormalizeMobile(dto.MobileNumber);
        var email = NormalizeEmail(dto.Email);
        var gender = dto.Gender?.Trim() ?? string.Empty;
        var address = dto.Address?.Trim();
        string? bloodGroup = null;

        if (string.IsNullOrWhiteSpace(firstName) ||
            string.IsNullOrWhiteSpace(mobile) ||
            string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(dto.Password))
        {
            return BadRequest(new
            {
                message = "First name, mobile number, email and password are required."
            });
        }

        if (dto.Password != dto.ConfirmPassword)
        {
            return BadRequest(new
            {
                message = "Password and confirm password do not match.",
                field = "confirmPassword"
            });
        }

        if (!IsValidGmail(email))
        {
            return BadRequest(new
            {
                message = "Only Gmail addresses are allowed.",
                field = "email"
            });
        }

        if (!IsValidIndianMobile(mobile))
        {
            return BadRequest(new
            {
                message = "Enter a valid mobile number.",
                field = "mobile"
            });
        }

        if (!string.IsNullOrWhiteSpace(dto.BloodGroup))
        {
            bloodGroup = NormalizeBloodGroup(dto.BloodGroup);
            if (bloodGroup == null)
            {
                return BadRequest(new
                {
                    message = "Select a valid blood group.",
                    field = "bloodGroup"
                });
            }
        }

        if (dto.DateOfBirth.HasValue)
        {
            if (dto.DateOfBirth.Value.Date > DateTime.Today)
            {
                return BadRequest(new
                {
                    message = "Date of birth cannot be in the future.",
                    field = "dob"
                });
            }

            if (CalculateAge(dto.DateOfBirth) > 120)
            {
                return BadRequest(new
                {
                    message = "Enter a realistic date of birth.",
                    field = "dob"
                });
            }
        }

        // Validate Hospital
        var hospital = await _context.Hospitals
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == dto.HospitalId && x.IsActive);

        if (hospital == null)
        {
            return BadRequest(new
            {
                message = "Selected hospital not found.",
                field = "hospitalId"
            });
        }

        var name = BuildName(firstName, lastName);

        await using IDbContextTransaction? transaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var emailInUsers = await _context.Users
            .AnyAsync(x => x.Email != null && x.Email.ToLower() == email);
        if (emailInUsers)
        {
            return BadRequest(new
            {
                message = "Email or mobile number already exists.",
                field = "email"
            });
        }

        if (await IsMobileUsedByClinicOrStaffAsync(mobile))
        {
            return BadRequest(new
            {
                message = "Mobile number already exists.",
                field = "mobile"
            });
        }

        var matchingPatients = await _context.Patients
            .Where(x => x.Phone == mobile || (x.Email != null && x.Email.ToLower() == email))
            .ToListAsync();

        Patient? patient = null;
        if (matchingPatients.Count > 0)
        {
            var canRecoverAbandonedRegistration =
                matchingPatients.Count == 1 &&
                matchingPatients[0].HospitalId == dto.HospitalId &&
                string.Equals(matchingPatients[0].Email, email, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(matchingPatients[0].Phone, mobile, StringComparison.Ordinal) &&
                string.Equals(matchingPatients[0].Name, name, StringComparison.OrdinalIgnoreCase) &&
                matchingPatients[0].DateOfBirth?.Date == dto.DateOfBirth?.Date &&
                string.IsNullOrWhiteSpace(matchingPatients[0].EmergencyContactName) &&
                string.IsNullOrWhiteSpace(matchingPatients[0].EmergencyContactPhone) &&
                !await HasPatientClinicalOrFinancialActivityAsync(matchingPatients[0].Id);

            if (!canRecoverAbandonedRegistration)
            {
                var mobileConflict = matchingPatients.Any(x => x.Phone == mobile);
                return BadRequest(new
                {
                    message = mobileConflict
                        ? "Mobile number already exists."
                        : "Email or mobile number already exists.",
                    field = mobileConflict ? "mobile" : "email"
                });
            }

            patient = matchingPatients[0];
            patient.Name = name;
            patient.Phone = mobile;
            patient.Age = CalculateAge(dto.DateOfBirth);
            patient.Gender = gender;
            patient.Email = email;
            patient.Address = address;
            patient.BloodGroup = bloodGroup ?? patient.BloodGroup;
            patient.DateOfBirth = dto.DateOfBirth;
        }
        else
        {
            var patientCode = await GenerateUniquePatientCodeAsync();
            patient = new Patient
            {
                PatientCode = patientCode,
                Name = name,
                Phone = mobile,
                Age = CalculateAge(dto.DateOfBirth),
                Gender = gender,
                Email = email,
                Address = address,
                BloodGroup = bloodGroup,
                DateOfBirth = dto.DateOfBirth,
                HospitalId = dto.HospitalId
            };

            _context.Patients.Add(patient);
        }

        var user = new User
        {
            Name = name,
            MobileNumber = mobile,
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
            Role = "Patient",
            HospitalId = dto.HospitalId,
            MustChangePassword = false,
            IsActive = true,
            EmailVerified = true
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        if (transaction != null)
        {
            await transaction.CommitAsync();
        }

        return Ok(new
        {
            message = "Patient registered successfully.",
            patientId = patient.Id,
            patientCode = patient.PatientCode,
            hospitalId = hospital.Id,
            hospitalName = hospital.Name,
            bloodGroup = patient.BloodGroup
        });
    }

    // Patient login is handled only by POST /api/Auth/login.

    // =====================================================

    // 2. Patient Dashboard

    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var hospital = await _context.Hospitals
            .FirstOrDefaultAsync(x => x.Id == patient.HospitalId);

        var now = DateTime.Today;

        var upcomingAppointment = await _context.Appointments
            .Include(x => x.Doctor)
            .Include(x => x.Hospital)
            .Where(x => x.PatientId == patient.Id &&
                        x.Date.Date >= now &&
                        x.Status != "Cancelled")
            .OrderBy(x => x.Date)
            .ThenBy(x => x.StartTime)
            .Select(x => new
            {
                appointmentId = x.Id,
                doctorName = x.Doctor.Name,
                hospitalName = x.Hospital.Name,
                date = x.Date,
                time = x.Date.Date
                 .Add(x.StartTime)
                 .ToString("hh:mm tt"),
                status = x.Status
            })
            .FirstOrDefaultAsync();

        var previousAppointments = await _context.Appointments
            .CountAsync(x => x.PatientId == patient.Id &&
                             x.Date.Date < now);

        var prescriptions = await _context.Prescriptions
            .CountAsync(x => x.PatientId == patient.Id);

        var medicalRecords = await _context.MedicalHistories
            .CountAsync(x => x.PatientId == patient.Id);

        var billsPending = await _context.Billings
            .CountAsync(x => x.PatientId == patient.Id &&
                             x.Status == "Pending");

        return Ok(new
        {
            patient = new
            {
                patient.Id,
                patient.PatientCode,
                patient.Name
            },

            hospital = new
            {
                hospitalId = hospital?.Id,
                hospitalName = hospital?.Name
            },

            cards = new
            {
                upcomingAppointment,
                previousAppointments,
                prescriptions,
                medicalRecords,
                billsPending
            },

            quickActions = new[]
            {
            "Book Appointment",
            "View Reports",
            "View Prescriptions",
            "Payments"
        },

            notifications = await _context.Notifications
                .Where(x =>
                    x.IsSent &&
                    x.PatientId == patient.Id)
                .OrderByDescending(x => x.CreatedAt)
                .Take(5)
                .ToListAsync()
        });
    }

    // =====================================================
    // 3. My Profile
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("profile")]
    public async Task<IActionResult> GetProfile()
    {
        var patient = await GetLoggedInPatient(includeHospital: true);

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var history = await _context.MedicalHistories
            .Where(x => x.PatientId == patient.Id)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync();

        return Ok(new
        {
            patient.Id,
            patient.PatientCode,
            patient.Name,
            patient.Gender,
            patient.DateOfBirth,
            patient.Age,
            patient.BloodGroup,

            mobile = patient.Phone,
            patient.Email,
            patient.Address,

            hospital = new
            {
                hospitalId = patient.HospitalId,
                hospitalName = patient.Hospital?.Name
            },

            emergencyContact = new
            {
                name = patient.EmergencyContactName,
                phone = patient.EmergencyContactPhone
            },

            medicalInformation = new
            {
                allergies = history?.Allergies,
                chronicDiseases = history?.ChronicDiseases,
                currentMedications = history?.CurrentMedications
            }
        });
    }

    [Authorize(Roles = "Patient")]
    [HttpPut("profile")]
    public async Task<IActionResult> UpdateProfile(PatientProfileUpdateDto dto)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var name = BuildName(dto.FirstName, dto.LastName);

        if (!string.IsNullOrWhiteSpace(name))
            patient.Name = name;

        patient.Gender = dto.Gender ?? patient.Gender;
        patient.DateOfBirth = dto.DateOfBirth ?? patient.DateOfBirth;
        patient.Age = CalculateAge(patient.DateOfBirth);

        patient.BloodGroup = dto.BloodGroup ?? patient.BloodGroup;
        patient.Phone = dto.MobileNumber ?? patient.Phone;
        patient.Email = dto.Email ?? patient.Email;
        patient.Address = dto.Address ?? patient.Address;

        patient.EmergencyContactName =
            dto.EmergencyContactName ?? patient.EmergencyContactName;

        patient.EmergencyContactPhone =
            dto.EmergencyContactPhone ?? patient.EmergencyContactPhone;

        var history = await _context.MedicalHistories
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(x => x.PatientId == patient.Id);

        if (history == null)
        {
            if (patient.HospitalId == null)
            {
                return BadRequest(new
                {
                    message = "Hospital is not assigned to this patient."
                });
            }

            history = new MedicalHistory
            {
                PatientId = patient.Id,
                HospitalId = patient.HospitalId.Value
            };

            _context.MedicalHistories.Add(history);
        }

        history.Allergies =
            dto.Allergies ?? history.Allergies;

        history.ChronicDiseases =
            dto.ChronicDiseases ?? history.ChronicDiseases;

        history.CurrentMedications =
            dto.CurrentMedications ?? history.CurrentMedications;

        var currentEmail = NormalizeEmail(GetEmail());
        var user = await _context.Users.FirstOrDefaultAsync(x =>
            x.Role == "Patient" &&
            x.Email != null &&
            x.Email.ToLower() == currentEmail);

        if (user != null)
        {
            user.Name = patient.Name;
            user.MobileNumber = patient.Phone;
            user.Email = patient.Email;
            user.HospitalId = patient.HospitalId;
        }

        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = "Profile updated successfully."
        });
    }

    // =====================================================
    // 4. Appointment Booking Supporting APIs
    // =====================================================

    private static string? FirstNonEmptyText(params string?[] values) =>
        values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();

    private static string? FormatResolvedAddress(string? explicitAddress, params string?[] parts)
    {
        if (!string.IsNullOrWhiteSpace(explicitAddress))
            return explicitAddress.Trim();

        var segments = parts
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return segments.Length > 0 ? string.Join(", ", segments) : null;
    }

    [Authorize(Roles = "Patient")]
    [HttpGet("branches")]
    public async Task<IActionResult> GetBranches()
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        if (patient.HospitalId == null)
        {
            return BadRequest(new { message = "Hospital is not assigned to the patient." });
        }

        var hospitalId = patient.HospitalId.Value;
        var hospital = await _context.Hospitals.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == hospitalId);
        var invoiceSettings = await _context.InvoiceSettings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.HospitalId == hospitalId);

        var branchRows = await _context.Branches.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        var mainBranchId = await _context.Branches.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .FirstOrDefaultAsync();

        var hospitalFallbackAddress = FirstNonEmptyText(
            FormatResolvedAddress(hospital?.Address, hospital?.City, hospital?.District, hospital?.State, hospital?.Country, hospital?.PostalCode),
            invoiceSettings?.ClinicAddress);

        var branches = branchRows.Select(x =>
        {
            var isMainBranch = mainBranchId.HasValue && x.Id == mainBranchId.Value;
            var branchAddress = FormatResolvedAddress(x.Address, x.City, x.District, x.State, x.Country, x.PostalCode);
            var resolvedAddress = branchAddress ?? (isMainBranch ? hospitalFallbackAddress : null);

            return new
            {
                branchId = x.Id,
                branchName = x.Name,
                address = resolvedAddress,
                phone = FirstNonEmptyText(x.Phone, isMainBranch ? invoiceSettings?.ClinicPhone : null, isMainBranch ? hospital?.Phone : null),
                email = FirstNonEmptyText(x.Email, isMainBranch ? invoiceSettings?.ClinicEmail : null, isMainBranch ? hospital?.Email : null),
                city = FirstNonEmptyText(x.City, isMainBranch ? hospital?.City : null),
                district = FirstNonEmptyText(x.District, isMainBranch ? hospital?.District : null),
                state = FirstNonEmptyText(x.State, isMainBranch ? hospital?.State : null),
                country = FirstNonEmptyText(x.Country, isMainBranch ? hospital?.Country : null),
                postalCode = FirstNonEmptyText(x.PostalCode, isMainBranch ? hospital?.PostalCode : null),
                clinicName = FirstNonEmptyText(invoiceSettings?.ClinicName, hospital?.Name),
                hospitalName = hospital?.Name,
                clinicAddress = hospitalFallbackAddress
            };
        }).ToList();

        return Ok(branches);
    }

    [Authorize(Roles = "Patient")]
    [HttpGet("branches/{branchId}/departments")]
    public async Task<IActionResult> GetDepartments(int branchId)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        if (patient.HospitalId == null)
        {
            return BadRequest(new { message = "Hospital is not assigned to the patient." });
        }

        var branchExists = await _context.Branches.AnyAsync(x =>
            x.Id == branchId &&
            x.HospitalId == patient.HospitalId.Value &&
            x.IsActive);

        if (!branchExists)
        {
            return BadRequest(new { message = "Invalid branch or branch is inactive." });
        }

        var departments = await _context.Doctors
            .Where(x =>
                x.HospitalId == patient.HospitalId.Value &&
                x.IsActive &&
                x.Specialization != null &&
                (
                    x.BranchId == branchId ||
                    _context.DoctorBranches.Any(db =>
                        db.DoctorId == x.Id &&
                        db.BranchId == branchId &&
                        db.HospitalId == patient.HospitalId.Value &&
                        db.IsActive)
                ))
            .Select(x => x.Specialization!)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync();

        return Ok(departments);
    }

    [Authorize(Roles = "Patient")]
    [HttpGet("doctors")]
    public async Task<IActionResult> GetDoctors(
        [FromQuery] int branchId,
        [FromQuery] string? department)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        if (patient.HospitalId == null)
        {
            return BadRequest(new { message = "Hospital is not assigned to the patient." });
        }

        if (branchId <= 0)
        {
            return BadRequest(new { message = "A valid branchId is required." });
        }

        var hospitalId = patient.HospitalId.Value;

        var branchExists = await _context.Branches.AnyAsync(x =>
            x.Id == branchId &&
            x.HospitalId == hospitalId &&
            x.IsActive);

        if (!branchExists)
        {
            return BadRequest(new { message = "Invalid branch or branch is inactive." });
        }

        var normalizedDepartment = string.IsNullOrWhiteSpace(department)
            ? null
            : department.Trim().ToLower();

        var today = DateTime.Today;
        var todayName = today.DayOfWeek.ToString();

        var doctorRows = await _context.Doctors
            .Where(x =>
                x.HospitalId == hospitalId &&
                x.IsActive &&
                (
                    x.BranchId == branchId ||
                    _context.DoctorBranches.Any(db =>
                        db.DoctorId == x.Id &&
                        db.BranchId == branchId &&
                        db.HospitalId == hospitalId &&
                        db.IsActive)
                ) &&
                (
                    normalizedDepartment == null ||
                    (x.Specialization != null &&
                     x.Specialization.Trim().ToLower() == normalizedDepartment)
                ))
            .OrderBy(x => x.Name)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Specialization,
                x.Qualification,
                x.Experience,
                x.Fees,
                x.Image
            })
            .ToListAsync();

        var doctorAvailability = new Dictionary<int, bool>();
        foreach (var row in doctorRows)
        {
            var windows = await ScheduleAvailabilityHelper.GetEffectiveWindowsAsync(
                _context, hospitalId, row.Id, today);
            doctorAvailability[row.Id] = windows.Any(w => w.BranchId == branchId && w.End > DateTime.Now.TimeOfDay);
        }

        var doctors = doctorRows.Select(x => new
        {
            doctorId = x.Id,
            doctorName = x.Name,
            department = x.Specialization,
            specialization = x.Specialization,
            qualification = x.Qualification,
            experience = x.Experience,
            consultationFee = x.Fees,
            fees = x.Fees,
            image = x.Image,
            branchId,
            availableToday = doctorAvailability.TryGetValue(x.Id, out var available) && available
        });

        return Ok(doctors);
    }

    // Receptionists and admins also need doctor availability for front-desk booking.
    // Patient-only endpoints elsewhere in this controller remain unchanged.
    [Authorize(Roles = "Patient,Receptionist,Reception,Admin")]
    [HttpGet("doctors/{doctorId}/slots")]
    public async Task<IActionResult> GetSlots(
        int doctorId,
        [FromQuery] int branchId,
        [FromQuery] DateTime date)
    {
        if (doctorId <= 0 || branchId <= 0)
        {
            return BadRequest(new { message = "Valid doctorId and branchId are required." });
        }

        if (date == default || date.Date < DateTime.Today)
        {
            return BadRequest(new { message = "Select a valid current or future date." });
        }

        int hospitalId;
        if (User.IsInRole("Patient"))
        {
            var patient = await GetLoggedInPatient();
            if (patient == null)
            {
                return NotFound(new { message = "Patient profile not found." });
            }

            if (patient.HospitalId == null)
            {
                return BadRequest(new { message = "Hospital is not assigned to the patient." });
            }

            hospitalId = patient.HospitalId.Value;
        }
        else
        {
            // Staff hospital identity must come from the authenticated token,
            // never from a query parameter supplied by the browser.
            hospitalId = GetHospitalId();
            if (hospitalId <= 0)
            {
                return Forbid();
            }

            if (User.IsInRole("Receptionist") || User.IsInRole("Reception"))
            {
                var branchClaim = User.FindFirst("BranchId")?.Value;
                if (!int.TryParse(branchClaim, out var assignedBranchId) ||
                    assignedBranchId <= 0 || assignedBranchId != branchId)
                {
                    return StatusCode(403, new
                    {
                        message = "Receptionist may view slots only for their assigned branch."
                    });
                }
            }
        }

        var branchExists = await _context.Branches.AnyAsync(x =>
            x.Id == branchId &&
            x.HospitalId == hospitalId &&
            x.IsActive);

        if (!branchExists)
        {
            return BadRequest(new { message = "Invalid branch or branch is inactive." });
        }

        var doctor = await _context.Doctors
            .FirstOrDefaultAsync(x =>
                x.Id == doctorId &&
                x.HospitalId == hospitalId &&
                x.IsActive);

        if (doctor == null)
        {
            return NotFound(new { message = "Doctor not found." });
        }

        var doctorAssignedToBranch =
            doctor.BranchId == branchId ||
            await _context.DoctorBranches.AnyAsync(db =>
                db.DoctorId == doctorId &&
                db.BranchId == branchId &&
                db.HospitalId == hospitalId &&
                db.IsActive);

        if (!doctorAssignedToBranch)
        {
            return BadRequest(new { message = "Doctor is not assigned to the selected branch." });
        }

        var setting = await _context.ScheduleSettings
            .Where(x => x.HospitalId == hospitalId)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        var slotDuration = setting?.SlotDuration ?? 30;
        if (slotDuration <= 0) slotDuration = 30;

        var windows = await ScheduleAvailabilityHelper.GetEffectiveWindowsAsync(
            _context, hospitalId, doctorId, date.Date);
        var branchWindows = windows.Where(x => x.BranchId == branchId).OrderBy(x => x.Start).ToList();
        if (branchWindows.Count == 0)
        {
            return Ok(new List<object>());
        }

        var bookedSlots = await _context.Appointments
            .Where(x =>
                x.DoctorId == doctorId &&
                x.HospitalId == hospitalId &&
                x.Date.Date == date.Date &&
                x.Status != "Cancelled")
            .Select(x => x.StartTime)
            .ToListAsync();

        var result = new List<object>();
        foreach (var window in branchWindows)
        {
            var current = window.Start;
            while (current.Add(TimeSpan.FromMinutes(slotDuration)) <= window.End)
            {
                var slotEnd = current.Add(TimeSpan.FromMinutes(slotDuration));
                if (window.BreakStart.HasValue && window.BreakEnd.HasValue &&
                    ScheduleAvailabilityHelper.TimeRangesOverlap(current, slotEnd, window.BreakStart.Value, window.BreakEnd.Value))
                {
                    current = window.BreakEnd.Value;
                    continue;
                }

                if (date.Date == DateTime.Today && date.Date.Add(current) <= DateTime.Now)
                {
                    current = slotEnd;
                    continue;
                }

                var booked = bookedSlots.Contains(current);
                result.Add(new
                {
                    start = date.Date.Add(current).ToString("hh:mm tt", CultureInfo.InvariantCulture),
                    end = date.Date.Add(slotEnd).ToString("hh:mm tt", CultureInfo.InvariantCulture),
                    status = booked ? "Booked" : "Available",
                    branchId,
                    source = window.Source
                });
                current = slotEnd;
            }
        }

        return Ok(result);
    }

    [Authorize(Roles = "Patient")]
    [HttpPost("appointments")]
    public async Task<IActionResult> BookAppointment(
        [FromBody] PatientPortalBookAppointmentDto dto)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        if (patient.HospitalId == null)
        {
            return BadRequest(new { message = "Hospital is not assigned to the patient." });
        }

        if (dto.BranchId <= 0 || dto.DoctorId <= 0)
        {
            return BadRequest(new { message = "Valid branch and doctor are required." });
        }

        if (dto.Date.Date < DateTime.Today)
        {
            return BadRequest(new { message = "Past appointment dates are not allowed." });
        }

        if (!TryParse12HourTime(dto.StartTime, out var appointmentStartTime))
        {
            return BadRequest(new
            {
                message = "Invalid StartTime. Use 12-hour format like 09:00 AM or 08:00 PM."
            });
        }

        var hospitalId = patient.HospitalId.Value;

        await using var bookingTransaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable);
        if (!await LockClinicForBookingAsync(hospitalId))
            return BadRequest(new { message = "Clinic not found." });

        var (dailyLimit, dailyBooked, subscriptionError) =
            await GetDailyCapacityAsync(hospitalId, dto.Date.Date);
        if (subscriptionError != null)
            return BadRequest(new { message = subscriptionError });
        if (dailyBooked >= dailyLimit)
            return Conflict(new
            {
                message = $"Clinic daily appointment limit reached for {dto.Date:yyyy-MM-dd}.",
                dailyLimit,
                booked = dailyBooked
            });

        var branchExists = await _context.Branches.AnyAsync(x =>
            x.Id == dto.BranchId &&
            x.HospitalId == hospitalId &&
            x.IsActive);

        if (!branchExists)
        {
            return BadRequest(new { message = "Invalid branch or branch is inactive." });
        }

        var doctor = await _context.Doctors
            .FirstOrDefaultAsync(x =>
                x.Id == dto.DoctorId &&
                x.HospitalId == hospitalId &&
                x.IsActive &&
                (
                    x.BranchId == dto.BranchId ||
                    _context.DoctorBranches.Any(db =>
                        db.DoctorId == x.Id &&
                        db.BranchId == dto.BranchId &&
                        db.HospitalId == hospitalId &&
                        db.IsActive)
                ));

        if (doctor == null)
        {
            return BadRequest(new { message = "Doctor not found in selected branch." });
        }

        var setting = await _context.ScheduleSettings
            .Where(x => x.HospitalId == hospitalId)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        var slotDuration = setting?.SlotDuration ?? 30;
        if (slotDuration <= 0) slotDuration = 30;

        var availability = await ScheduleAvailabilityHelper.ValidateBookableSlotAsync(
            _context,
            hospitalId,
            dto.DoctorId,
            dto.BranchId,
            dto.Date.Date,
            appointmentStartTime,
            slotDuration);

        if (!availability.ok)
        {
            return BadRequest(new { message = availability.message });
        }

        var slotBooked = await _context.Appointments.AnyAsync(x =>
            x.DoctorId == dto.DoctorId &&
            x.BranchId == dto.BranchId &&
            x.HospitalId == hospitalId &&
            x.Date.Date == dto.Date.Date &&
            x.StartTime == appointmentStartTime &&
            x.Status != "Cancelled");

        if (slotBooked)
        {
            return BadRequest(new { message = "Selected slot is already booked." });
        }

        var appointment = new Appointment
        {
            PatientId = patient.Id,
            DoctorId = dto.DoctorId,
            HospitalId = hospitalId,
            BranchId = dto.BranchId,
            Date = dto.Date.Date,
            StartTime = appointmentStartTime,
            ChiefComplaints = dto.ReasonForVisit,
            TokenNumber = $"APT-{DateTime.UtcNow:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}",
            BookingType = "Online",
            ConsultationFee = doctor.Fees,
            PaymentStatus = "Pending",
            Status = "Pending"
        };

        _context.Appointments.Add(appointment);
        await _context.SaveChangesAsync();

        // Create the single OP billing invoice in the booking transaction so online
        // Cashfree payment orders and invoice allocation reconcile cleanly.
        Billing? opBill = null;
        if (appointment.ConsultationFee > 0m)
        {
            opBill = new Billing
            {
                AppointmentId = appointment.Id,
                PatientId = patient.Id,
                DoctorId = dto.DoctorId,
                HospitalId = hospitalId,
                BranchId = dto.BranchId,
                BillingType = "OP",
                ConsultationCharge = appointment.ConsultationFee,
                LabCharge = 0m,
                MedicineCharge = 0m,
                SubTotal = appointment.ConsultationFee,
                Discount = 0m,
                TaxableAmount = appointment.ConsultationFee,
                GstPercentage = 0m,
                GstAmount = 0m,
                TaxType = "None",
                TotalAmount = appointment.ConsultationFee,
                PaymentMode = "Cashfree",
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };
            _context.Billings.Add(opBill);
            await _context.SaveChangesAsync();
            opBill.InvoiceNumber = $"BILL-{opBill.Id}";
            await _context.SaveChangesAsync();
        }

        await bookingTransaction.CommitAsync();

        await CreateNotification(
            patient.Id,
            "Appointment Booked",
            $"Appointment {appointment.TokenNumber} has been booked successfully.");

        return Ok(new
        {
            message = "Please complete the consultation fee payment to confirm your appointment.",
            appointmentId = appointment.Id,
            billId = opBill?.Id,
            invoiceNumber = opBill?.InvoiceNumber,
            patientId = patient.Id,
            hospitalId,
            branchId = dto.BranchId,
            doctorId = dto.DoctorId,
            doctorName = doctor.Name,
            consultationFee = doctor.Fees,
            appointmentDate = appointment.Date.ToString("yyyy-MM-dd"),
            appointmentTime = appointment.Date.Date
                .Add(appointment.StartTime)
                .ToString("hh:mm tt", CultureInfo.InvariantCulture),
            reasonForVisit = dto.ReasonForVisit,
            status = appointment.Status
        });
    }

    // =====================================================
    // 5. Appointment Details
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("appointments")]
    public async Task<IActionResult> GetAppointments()
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var appointments = await _context.Appointments
            .Include(x => x.Doctor)
            .Include(x => x.Hospital)
            .Include(x => x.Branch)
            .Where(x => x.PatientId == patient.Id)
            .OrderByDescending(x => x.Date)
            .ThenByDescending(x => x.StartTime)
            .Select(x => new
            {
                appointmentId = x.Id,
                appointmentNumber = x.TokenNumber,

                hospital = x.Hospital.Name,
                branch = x.Branch != null ? x.Branch.Name : null,

                doctor = x.Doctor.Name,

                date = x.Date,
                time = x.Date.Date
                 .Add(x.StartTime)
                 .ToString("hh:mm tt"),
                bookingType = x.BookingType,


                reasonForVisit = x.ChiefComplaints,

                status = x.Status
            })
            .ToListAsync();

        return Ok(appointments);
    }

    [Authorize(Roles = "Patient")]
    [HttpGet("appointments/{id}")]
    public async Task<IActionResult> GetAppointmentDetails(int id)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var appointment = await _context.Appointments
            .Include(x => x.Doctor)
            .Include(x => x.Hospital)
            .Include(x => x.Branch)
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id);

        if (appointment == null)
        {
            return NotFound(new { message = "Appointment not found." });
        }

        return Ok(new
        {
            appointmentId = appointment.Id,

            appointmentNumber = appointment.TokenNumber,

            hospital = appointment.Hospital.Name,

            branch = appointment.Branch?.Name,

            doctor = appointment.Doctor.Name,

            date = appointment.Date,

            time = appointment.Date.Date
                .Add(appointment.StartTime)
                .ToString("hh:mm tt", CultureInfo.InvariantCulture),

            reasonForVisit = appointment.ChiefComplaints,

            status = appointment.Status,

            actions = new[]
            {
            "Cancel Appointment",
            "Reschedule Appointment",
            "Download Confirmation"
        }
        });
    }

    // =====================================================
    // 6. Live token and queue tracking
    // The frontend can call this endpoint every 10-15 seconds.
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("appointments/{id}/queue-status")]
    public async Task<IActionResult> GetQueueStatus(int id)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var appointment = await _context.Appointments
            .AsNoTracking()
            .Include(x => x.Doctor)
            .Include(x => x.Branch)
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id);

        if (appointment == null)
        {
            return NotFound(new { message = "Appointment not found." });
        }

        var tokenAvailable =
            appointment.PaymentStatus == "Paid" &&
            !string.IsNullOrWhiteSpace(appointment.TokenNumber) &&
            appointment.TokenNumber.StartsWith("TKN", StringComparison.OrdinalIgnoreCase);

        if (!tokenAvailable)
        {
            return Ok(new
            {
                appointmentId = appointment.Id,
                tokenAvailable = false,
                tokenNumber = (string?)null,
                currentToken = (string?)null,
                patientsAhead = 0,
                queuePosition = 0,
                estimatedWaitingMinutes = 0,
                status = appointment.Status,
                paymentStatus = appointment.PaymentStatus,
                message = appointment.PaymentStatus == "Paid"
                    ? "Your queue token is being generated."
                    : "Complete payment to receive your queue token.",
                lastUpdatedAt = DateTime.UtcNow
            });
        }

        var queue = await _context.Appointments
            .AsNoTracking()
            .Where(x =>
                x.DoctorId == appointment.DoctorId &&
                x.BranchId == appointment.BranchId &&
                x.Date.Date == appointment.Date.Date &&
                x.PaymentStatus == "Paid" &&
                x.Status != "Cancelled" &&
                x.Status != "NoShow" &&
                x.TokenNumber.StartsWith("TKN"))
            .Select(x => new
            {
                x.Id,
                x.TokenNumber,
                x.Status,
                x.StartTime,
                x.CreatedAt
            })
            .ToListAsync();

        var orderedQueue = queue
            .OrderBy(x => ParseTokenSequence(x.TokenNumber))
            .ThenBy(x => x.StartTime)
            .ThenBy(x => x.CreatedAt)
            .ToList();

        var currentServing = orderedQueue
            .FirstOrDefault(x => NormalizeQueueStatus(x.Status) == "InConsultation")
            ?? orderedQueue.FirstOrDefault(x => NormalizeQueueStatus(x.Status) == "Called");

        var patientIndex = orderedQueue.FindIndex(x => x.Id == appointment.Id);
        var patientsAhead = orderedQueue.Count(x =>
            x.Id != appointment.Id &&
            ParseTokenSequence(x.TokenNumber) < ParseTokenSequence(appointment.TokenNumber) &&
            NormalizeQueueStatus(x.Status) is "Waiting" or "Called" or "InConsultation");

        var setting = await _context.ScheduleSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.HospitalId == appointment.HospitalId);

        var slotDuration = setting?.SlotDuration > 0
            ? setting.SlotDuration
            : 30;

        var estimatedWaitingMinutes = patientsAhead * slotDuration;
        var normalizedStatus = NormalizeQueueStatus(appointment.Status);

        var liveQueue = orderedQueue.Select(x => new
        {
            tokenNumber = x.TokenNumber,
            status = NormalizeQueueStatus(x.Status),
            isCurrentPatient = x.Id == appointment.Id
        });

        return Ok(new
        {
            appointmentId = appointment.Id,
            tokenAvailable = true,
            tokenNumber = appointment.TokenNumber,
            currentToken = currentServing?.TokenNumber,
            queuePosition = patientIndex >= 0 ? patientIndex + 1 : 0,
            patientsAhead,
            estimatedWaitingMinutes,
            slotDurationMinutes = slotDuration,
            status = normalizedStatus,
            appointmentStatus = appointment.Status,
            paymentStatus = appointment.PaymentStatus,
            doctorName = appointment.Doctor?.Name,
            branchName = appointment.Branch?.Name,
            appointmentDate = appointment.Date.ToString("yyyy-MM-dd"),
            appointmentTime = appointment.Date.Date
                .Add(appointment.StartTime)
                .ToString("hh:mm tt", CultureInfo.InvariantCulture),
            isAboutToBeCalled = patientsAhead <= 2 && normalizedStatus == "Waiting",
            message = normalizedStatus switch
            {
                "Called" => "Your token has been called.",
                "InConsultation" => "Your consultation is in progress.",
                "Completed" => "Your consultation is completed.",
                _ when patientsAhead == 0 => "You are next in the queue.",
                _ when patientsAhead <= 2 => "Your token is about to be called.",
                _ => $"There are {patientsAhead} patient(s) ahead of you."
            },
            queue = liveQueue,
            lastUpdatedAt = DateTime.UtcNow
        });
    }

    // Alias for clients that request only token tracking.
    [Authorize(Roles = "Patient")]
    [HttpGet("appointments/{id}/token")]
    public Task<IActionResult> GetAppointmentToken(int id)
    {
        return GetQueueStatus(id);
    }

    [Authorize(Roles = "Patient")]
    [HttpPatch("appointments/{id}/cancel")]
    public async Task<IActionResult> CancelAppointment(int id)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var appointment = await _context.Appointments
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id);

        if (appointment == null)
        {
            return NotFound(new { message = "Appointment not found." });
        }

        if (appointment.Status == "Completed")
        {
            return BadRequest(new
            {
                message = "Completed appointments cannot be cancelled."
            });
        }

        if (appointment.Status == "Cancelled")
        {
            return BadRequest(new
            {
                message = "Appointment is already cancelled."
            });
        }

        appointment.Status = "Cancelled";

        await _context.SaveChangesAsync();

        await CreateNotification(
            patient.Id,
            "Appointment Cancelled",
            $"Appointment {appointment.TokenNumber} has been cancelled.");

        return Ok(new
        {
            message = "Appointment cancelled successfully."
        });
    }

    [Authorize(Roles = "Patient")]
    [HttpPut("appointments/{id}/reschedule")]
    public async Task<IActionResult> RescheduleAppointment(
        int id,
        [FromBody] PatientPortalRescheduleDto dto)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        if (patient.HospitalId == null)
            return BadRequest(new { message = "Hospital is not assigned to the patient." });

        await using var rescheduleTransaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable);
        if (!await LockClinicForBookingAsync(patient.HospitalId.Value))
            return BadRequest(new { message = "Clinic not found." });

        var appointment = await _context.Appointments
            .FirstOrDefaultAsync(x => x.Id == id && x.PatientId == patient.Id &&
                                      x.HospitalId == patient.HospitalId.Value);

        if (appointment == null)
        {
            return NotFound(new { message = "Appointment not found." });
        }

        if (appointment.Status == "Cancelled")
        {
            return BadRequest(new { message = "Cancelled appointment cannot be rescheduled." });
        }

        if (!TryParse12HourTime(dto.StartTime, out var newStartTime))
        {
            return BadRequest(new
            {
                message = "Invalid StartTime. Use 12-hour format like 09:00 AM or 08:00 PM."
            });
        }

        if (dto.Date.Date.Add(newStartTime) <= DateTime.Now)
        {
            return BadRequest(new { message = "Selected appointment time has already passed." });
        }

        if (appointment.Status is "Completed" or "NoShow" or "PrescriptionAdded")
            return BadRequest(new { message = "This appointment can no longer be rescheduled." });

        var (dailyLimit, dailyBooked, subscriptionError) =
            await GetDailyCapacityAsync(appointment.HospitalId, dto.Date.Date);
        if (subscriptionError != null)
            return BadRequest(new { message = subscriptionError });

        // A same-day reschedule keeps its existing quota slot. A date change
        // releases the old day's slot and requires capacity on the new date.
        if (appointment.Date.Date != dto.Date.Date && dailyBooked >= dailyLimit)
            return Conflict(new
            {
                message = $"Clinic daily appointment limit reached for {dto.Date:yyyy-MM-dd}.",
                dailyLimit,
                booked = dailyBooked
            });

        var setting = await _context.ScheduleSettings.AsNoTracking()
            .Where(x => x.HospitalId == appointment.HospitalId)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();
        var slotDuration = setting?.SlotDuration ?? 30;
        if (slotDuration <= 0) slotDuration = 30;
        if (!appointment.BranchId.HasValue)
            return BadRequest(new { message = "Appointment branch is missing." });

        var availability = await ScheduleAvailabilityHelper.ValidateBookableSlotAsync(
            _context, appointment.HospitalId, appointment.DoctorId, appointment.BranchId.Value,
            dto.Date.Date, newStartTime, slotDuration);
        if (!availability.ok)
            return BadRequest(new { message = availability.message });

        var slotBooked = await _context.Appointments.AnyAsync(x =>
            x.Id != id &&
            x.DoctorId == appointment.DoctorId &&
            x.BranchId == appointment.BranchId &&
            x.HospitalId == appointment.HospitalId &&
            x.Date.Date == dto.Date.Date &&
            x.StartTime == newStartTime &&
            x.Status != "Cancelled");

        if (slotBooked)
        {
            return BadRequest(new { message = "Selected slot is already booked." });
        }

        appointment.Date = dto.Date.Date;
        appointment.StartTime = newStartTime;
        appointment.Status = "Pending";

        await _context.SaveChangesAsync();
        await rescheduleTransaction.CommitAsync();

        await CreateNotification(
            patient.Id,
            "Appointment Rescheduled",
            $"Appointment {appointment.TokenNumber} has been rescheduled.");

        return Ok(new
        {
            message = "Appointment rescheduled successfully.",
            appointmentId = appointment.Id,
            appointmentNumber = appointment.TokenNumber,
            date = appointment.Date.ToString("yyyy-MM-dd"),
            time = appointment.Date.Date
                .Add(appointment.StartTime)
                .ToString("hh:mm tt", CultureInfo.InvariantCulture),
            status = appointment.Status
        });
    }

    // =====================================================
    // 6. Medical History
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("medical-history")]
    public async Task<IActionResult> GetMedicalHistory()
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var data = await _context.Appointments
            .Include(x => x.Doctor)
            .Include(x => x.Hospital)
            .Include(x => x.Branch)
            .Where(x => x.PatientId == patient.Id)
            .OrderByDescending(x => x.Date)
            .Select(x => new
            {
                visitId = x.Id,

                hospital = x.Hospital.Name,
                branch = x.Branch != null ? x.Branch.Name : null,

                doctorName = x.Doctor.Name,

                date = x.Date,

                conditions = x.ChiefComplaints,

                reports = _context.AppointmentDocuments
                    .Where(d => d.AppointmentId == x.Id)
                    .Select(d => new
                    {
                        d.FileName,
                        d.FilePath
                    })
                    .ToList(),

                prescriptions = _context.Prescriptions
                    .Where(p => p.AppointmentId == x.Id)
                    .Select(p => new
                    {
                        p.Id,
                        p.Diagnosis,
                        p.Status
                    })
                    .ToList()
            })
            .ToListAsync();

        return Ok(data);
    }

    // =====================================================
    // 7. Prescription
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("prescriptions")]
    public async Task<IActionResult> GetPrescriptions()
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var data = await _context.Prescriptions
            .Include(x => x.Appointment)
                .ThenInclude(a => a!.Doctor)
            .Include(x => x.Appointment)
                .ThenInclude(a => a!.Hospital)
            .Include(x => x.Appointment)
                .ThenInclude(a => a!.Branch)
            .Include(x => x.Medicines)
            .Where(x => x.PatientId == patient.Id)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                prescriptionId = x.Id,

                hospital = x.Appointment!.Hospital.Name,
                branch = x.Appointment.Branch != null
                            ? x.Appointment.Branch.Name
                            : null,

                doctorName = x.Appointment.Doctor.Name,

                specialization = x.Appointment.Doctor.Specialization,

                x.Diagnosis,

                x.Instructions,

                x.FollowUpDate,

                x.Status,

                medicines = x.Medicines.Select(m => new
                {
                    m.MedicineName,
                    m.Dosage,
                    m.Frequency,
                    m.Duration,
                    instructions = m.Notes
                })
            })
            .ToListAsync();

        return Ok(data);
    }

    [Authorize(Roles = "Patient")]
    [HttpGet("prescriptions/{id}")]
    public async Task<IActionResult> GetPrescriptionDetails(int id)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new { message = "Patient profile not found." });
        }

        var prescription = await _context.Prescriptions
            .Include(x => x.Appointment)
                .ThenInclude(a => a!.Doctor)
            .Include(x => x.Appointment)
                .ThenInclude(a => a!.Hospital)
            .Include(x => x.Appointment)
                .ThenInclude(a => a!.Branch)
            .Include(x => x.Medicines)
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id);

        if (prescription == null)
        {
            return NotFound(new { message = "Prescription not found." });
        }

        return Ok(new
        {
            prescriptionId = prescription.Id,

            hospital = prescription.Appointment!.Hospital.Name,

            branch = prescription.Appointment.Branch != null
                        ? prescription.Appointment.Branch.Name
                        : null,

            doctorDetails = new
            {
                doctorId = prescription.Appointment.DoctorId,
                doctorName = prescription.Appointment.Doctor.Name,
                specialization = prescription.Appointment.Doctor.Specialization
            },

            prescription.Diagnosis,

            medicineList = prescription.Medicines.Select(m => new
            {
                m.MedicineName,
                m.Dosage,
                m.Frequency,
                m.Duration,
                instructions = m.Notes
            }),

            prescription.Instructions,

            prescription.FollowUpDate,

            prescription.Status,

            buttons = new[]
            {
            "Download PDF",
            "Print",
            "Share"
        }
        });
    }

    // =====================================================

    // 8. Billing & Payment

    // =====================================================

    // =====================================================
    // 8. Billing & Payment
    // =====================================================

    private static string? NormalizeBillingType(string? billingType)
    {
        if (string.IsNullOrWhiteSpace(billingType))
        {
            return null;
        }

        var allowedTypes = new[]
        {
        "OP",
        "Lab",
        "Pharmacy"
    };

        return allowedTypes.FirstOrDefault(x =>
            x.Equals(
                billingType.Trim(),
                StringComparison.OrdinalIgnoreCase));
    }

    // =====================================================
    // GET PATIENT BILLS
    // Supports OP, Lab and Pharmacy filters
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("bills")]
    public async Task<IActionResult> GetBills(
        [FromQuery] string? billingType = null,
        [FromQuery] string? status = null)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var normalizedType =
            NormalizeBillingType(billingType);

        if (!string.IsNullOrWhiteSpace(billingType) &&
            normalizedType == null)
        {
            return BadRequest(new
            {
                message =
                    "BillingType must be OP, Lab, or Pharmacy."
            });
        }

        var query = _context.Billings
            .AsNoTracking()
            .Include(x => x.Appointment)
            .Include(x => x.Doctor)
            .Include(x => x.Branch)
            .Where(x =>
                x.PatientId == patient.Id &&
                x.HospitalId == patient.HospitalId);

        if (normalizedType != null)
        {
            query = query.Where(x =>
                x.BillingType == normalizedType);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus =
                status.Trim().ToLower();

            query = query.Where(x =>
                x.Status.ToLower() ==
                normalizedStatus);
        }

        var bills = await query
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                billId = x.Id,
                billNumber = x.InvoiceNumber ?? ("BILL-" + x.Id),
                invoiceNumber = x.InvoiceNumber ?? ("BILL-" + x.Id),

                billingType = x.BillingType,

                appointmentId = x.AppointmentId,

                appointmentNumber =
                    x.Appointment != null
                        ? x.Appointment.TokenNumber
                        : null,

                doctorId = x.DoctorId,

                doctorName =
                    x.Doctor != null
                        ? x.Doctor.Name
                        : null,

                hospitalId = x.HospitalId,

                branchId = x.BranchId,

                branchName =
                    x.Branch != null
                        ? x.Branch.Name
                        : null,

                consultationCharge =
                    x.ConsultationCharge,

                labCharge =
                    x.LabCharge,

                medicineCharge =
                    x.MedicineCharge,

                subTotal =
                    x.SubTotal,

                discountPercentage = x.Discount,
                discountAmount = x.DiscountAmount,
                taxableAmount = x.TaxableAmount,
                taxType = x.TaxType,
                cgstPercentage = x.CgstPercentage,
                cgstAmount = x.CgstAmount,
                sgstPercentage = x.SgstPercentage,
                sgstAmount = x.SgstAmount,
                igstPercentage = x.IgstPercentage,
                igstAmount = x.IgstAmount,

                gstPercentage =
                    x.GstPercentage,

                gstAmount =
                    x.GstAmount,

                totalAmount =
                    x.TotalAmount,

                paymentMode =
                    x.PaymentMode,

                status =
                    x.Status,

                createdAt =
                    x.CreatedAt,

                buttons = x.Status == "Paid"
                    ? new[]
                    {
                    "Download Invoice"
                    }
                    : new[]
                    {
                    "Pay Now",
                    "Download Invoice"
                    }
            })
            .ToListAsync();

        return Ok(bills);
    }

    // =====================================================
    // GET SINGLE BILL DETAILS
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("bills/{id:int}")]
    public async Task<IActionResult> GetBillDetails(int id)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var bill = await _context.Billings
            .AsNoTracking()
            .Include(x => x.Appointment)
            .Include(x => x.Doctor)
            .Include(x => x.Hospital)
            .Include(x => x.Branch)
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id &&
                x.HospitalId == patient.HospitalId);

        if (bill == null)
        {
            return NotFound(new
            {
                message = "Bill not found."
            });
        }

        var invoiceSettings = await _context.InvoiceSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.HospitalId == bill.HospitalId);

        static string? PreferInvoiceValue(string? configured, string? fallback) =>
            !string.IsNullOrWhiteSpace(configured) ? configured : fallback;

        var clinic = new
        {
            name = PreferInvoiceValue(invoiceSettings?.ClinicName, bill.Hospital?.Name),
            address = PreferInvoiceValue(invoiceSettings?.ClinicAddress, bill.Hospital?.Address),
            phone = PreferInvoiceValue(invoiceSettings?.ClinicPhone, bill.Hospital?.Phone),
            email = PreferInvoiceValue(invoiceSettings?.ClinicEmail, bill.Hospital?.Email),
            gstin = PreferInvoiceValue(invoiceSettings?.GstNumber, bill.Hospital?.Gstin),
            registrationNumber = PreferInvoiceValue(invoiceSettings?.RegistrationNumber, bill.Hospital?.RegistrationNumber),
            logoUrl = PreferInvoiceValue(invoiceSettings?.LogoUrl, bill.Hospital?.LogoUrl),
            headerTitle = invoiceSettings?.HeaderTitle,
            headerSubtitle = invoiceSettings?.HeaderSubtitle,
            footerNote = invoiceSettings?.FooterNote,
            invoiceTemplate = invoiceSettings?.InvoiceTemplate ?? "Professional",
            accentColor = invoiceSettings?.AccentColor ?? "#0f9d9d",
            city = bill.Hospital?.City,
            state = bill.Hospital?.State,
            district = bill.Hospital?.District,
            country = bill.Hospital?.Country,
            postalCode = bill.Hospital?.PostalCode
        };

        return Ok(new
        {
            billId = bill.Id,
            billNumber = bill.InvoiceNumber ?? ("BILL-" + bill.Id),
            invoiceNumber = bill.InvoiceNumber ?? ("BILL-" + bill.Id),

            billingType = bill.BillingType,

            appointmentId = bill.AppointmentId,

            appointmentNumber =
                bill.Appointment?.TokenNumber,

            patientId = bill.PatientId,

            doctorId = bill.DoctorId,

            doctorName =
                bill.Doctor?.Name,

            hospitalId = bill.HospitalId,

            hospitalName =
                bill.Hospital?.Name,

            branchId = bill.BranchId,

            branchName =
                bill.Branch?.Name,

            consultationCharge =
                bill.ConsultationCharge,

            labCharge =
                bill.LabCharge,

            medicineCharge =
                bill.MedicineCharge,

            subTotal =
                bill.SubTotal,

            discountPercentage = bill.Discount,
            discountAmount = bill.DiscountAmount,
            taxableAmount = bill.TaxableAmount,
            taxType = bill.TaxType,
            cgstPercentage = bill.CgstPercentage,
            cgstAmount = bill.CgstAmount,
            sgstPercentage = bill.SgstPercentage,
            sgstAmount = bill.SgstAmount,
            igstPercentage = bill.IgstPercentage,
            igstAmount = bill.IgstAmount,

            gstPercentage =
                bill.GstPercentage,

            gstAmount =
                bill.GstAmount,

            totalAmount =
                bill.TotalAmount,

            paymentMode =
                bill.PaymentMode,

            status =
                bill.Status,

            createdAt =
                bill.CreatedAt,

            patientName = patient.Name,
            patientCode = patient.PatientCode,
            patientPhone = patient.Phone,
            patientAge = patient.Age,
            patientGender = patient.Gender,
            doctorSpecialization = bill.Doctor?.Specialization,
            appointmentTokenNumber = bill.Appointment?.TokenNumber,
            appointmentDate = bill.Appointment?.Date,
            bookingType = bill.Appointment?.BookingType,
            clinic
        });
    }

    // =====================================================
    // PAY PATIENT BILL
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpPost("bills/{id:int}/pay")]
    public async Task<IActionResult> PayBill(
        int id,
        [FromBody] PatientPortalPaymentDto dto)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var bill = await _context.Billings
            .Include(x => x.Appointment)
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id &&
                x.HospitalId == patient.HospitalId);

        if (bill == null)
        {
            return NotFound(new
            {
                message = "Bill not found."
            });
        }

        if (bill.Status.Equals(
                "Paid",
                StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new
            {
                message = "Bill is already paid."
            });
        }

        var allowedModes = new[]
        {
        "Cash",
        "Card",
        "UPI",
        "Online"
    };

        var paymentMode =
            allowedModes.FirstOrDefault(x =>
                x.Equals(
                    dto.PaymentMode?.Trim(),
                    StringComparison.OrdinalIgnoreCase));

        if (paymentMode == null)
        {
            return BadRequest(new
            {
                message =
                    "PaymentMode must be Cash, Card, UPI, or Online."
            });
        }

        bill.PaymentMode =
            paymentMode;

        bill.Status =
            "Paid";

        // OP payment confirms the appointment.
        if (bill.BillingType.Equals(
                "OP",
                StringComparison.OrdinalIgnoreCase) &&
            bill.Appointment != null)
        {
            bill.Appointment.PaymentStatus =
                "Paid";

            if (bill.Appointment.Status == "Pending")
            {
                bill.Appointment.Status =
                    "Confirmed";
            }

            // Generate queue token after successful OP payment.
            if (string.IsNullOrWhiteSpace(
                    bill.Appointment.TokenNumber) ||
                !bill.Appointment.TokenNumber.StartsWith(
                    "TKN",
                    StringComparison.OrdinalIgnoreCase))
            {
                var date = bill.Appointment.Date.Date;

                var tokenCount =
                    await _context.Appointments.CountAsync(x =>
                        x.DoctorId ==
                            bill.Appointment.DoctorId &&
                        x.BranchId ==
                            bill.Appointment.BranchId &&
                        x.Date.Date == date &&
                        x.PaymentStatus == "Paid" &&
                        x.Id != bill.Appointment.Id);

                bill.Appointment.TokenNumber =
                    $"TKN-{tokenCount + 1:D3}";
            }
        }

        await _context.SaveChangesAsync();

        await CreateNotification(
            patient.Id,
            "Payment Completed",
            $"{bill.BillingType} payment completed for BILL-{bill.Id}.");

        return Ok(new
        {
            message =
                "Payment completed successfully.",

            billId =
                bill.Id,

            billingType =
                bill.BillingType,

            totalAmount =
                bill.TotalAmount,

            status =
                bill.Status,

            paymentMode =
                bill.PaymentMode,

            appointmentId =
                bill.AppointmentId,

            appointmentStatus =
                bill.Appointment?.Status,

            appointmentPaymentStatus =
                bill.Appointment?.PaymentStatus,

            tokenNumber =
                bill.Appointment?.TokenNumber
        });
    }

    // =====================================================
    // 9. Notifications
    // =====================================================

    [Authorize(Roles = "Patient")]
    [HttpGet("notifications")]
    public async Task<IActionResult> GetNotifications()
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var notifications = await _context.Notifications
            .Where(x =>
                x.IsSent &&
                x.PatientId == patient.Id)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id,
                x.Title,
                x.Message,
                x.IsRead,
                x.CreatedAt
            })
            .ToListAsync();

        return Ok(notifications);
    }

    [Authorize(Roles = "Patient")]
    [HttpPatch("notifications/{id}/read")]
    public async Task<IActionResult> MarkNotificationAsRead(int id)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var notification = await _context.Notifications
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id);

        if (notification == null)
        {
            return NotFound(new
            {
                message = "Notification not found."
            });
        }

        notification.IsRead = true;

        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = "Notification marked as read."
        });
    }

    [Authorize(Roles = "Patient")]
    [HttpDelete("notifications/{id}")]
    public async Task<IActionResult> DeleteNotification(int id)
    {
        var patient = await GetLoggedInPatient();

        if (patient == null)
        {
            return NotFound(new
            {
                message = "Patient profile not found."
            });
        }

        var notification = await _context.Notifications
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.PatientId == patient.Id);

        if (notification == null)
        {
            return NotFound(new
            {
                message = "Notification not found."
            });
        }

        _context.Notifications.Remove(notification);

        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = "Notification deleted successfully."
        });

    }
    [Authorize(Roles = "Patient")]
    [HttpGet("doctor/{doctorId}/consultation-fee")]
    public async Task<IActionResult> GetConsultationFee(int doctorId)
    {
        var doctor = await _context.Doctors
            .FirstOrDefaultAsync(x => x.Id == doctorId);

        if (doctor == null)
        {
            return NotFound(new
            {
                message = "Doctor not found."
            });
        }

        return Ok(new
        {
            doctorId = doctor.Id,
            doctorName = doctor.Name,
            consultationFee = doctor.Fees
        });
    }
}
