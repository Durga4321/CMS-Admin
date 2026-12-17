using AuthDemo.Data;
using AuthDemo.DTOs;
using AuthDemo.Helpers;
using AuthDemo.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Linq;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AuthDemo.Controllers;

[ApiController]
[Route("api/clinics")]
[Authorize(Roles = "Admin")]
public class ClinicController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<ClinicController>? _logger;

    public ClinicController(AppDbContext context, ILogger<ClinicController>? logger = null)
    {
        _context = context;
        _logger = logger;
    }

    private int UserId =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    private static string BuildAddress(CreateClinicDto dto, PostalLocation? postal = null) =>
        !string.IsNullOrWhiteSpace(dto.Address) ? dto.Address.Trim() :
        !string.IsNullOrWhiteSpace(dto.Location) ? dto.Location.Trim() :
        string.Join(", ", new[] { postal?.City ?? dto.City, postal?.State ?? dto.State, postal?.Country ?? dto.Country, dto.PostalCode }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim()));

    private sealed record PostalLocation(string City, string District, string State, string Country);

    private async Task<(PostalLocation? Location, string? Error, int Status)> LookupPostalAsync(CreateClinicDto dto)
    {
        var lookup = await PostalLookupHelper.LookupAsync(
            dto.PostalCode,
            _logger,
            HttpContext.RequestAborted,
            dto.City,
            dto.District);

        if (lookup.Location == null)
            return (null, lookup.ErrorMessage, lookup.StatusCode);

        var loc = lookup.Location;
        return (new PostalLocation(loc.City, loc.District, loc.State, loc.Country), null, 200);
    }

    private Task<User?> CurrentAdminAsync() => _context.Users
        .FirstOrDefaultAsync(x => x.Id == UserId && x.Role == "Admin" && x.IsActive);

    private static string? ValidateClinic(CreateClinicDto dto)
    {
        var name = dto.ClinicName?.Trim() ?? string.Empty;
        var email = dto.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var phone = dto.PhoneNumber?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email) ||
            !new EmailAddressAttribute().IsValid(email))
            return "Valid clinic name and email are required.";

        if (name.Length > 200 || email.Length > 200)
            return "Clinic name and email must be at most 200 characters.";

        if (!Regex.IsMatch(phone, @"^[6-9]\d{9}$"))
            return "Enter a valid 10-digit Indian clinic phone number.";

        return null;
    }

    // POST /api/clinics
    // Create the clinic and Main Branch before the first subscription purchase.
    // The clinic is NOT subscription-activated by this operation.
    // Operational API access must remain blocked by the onboarding/subscription gate.
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateClinicDto dto)
    {
        if (dto == null)
            return BadRequest(new { message = "Clinic details are required." });

        var validationError = ValidateClinic(dto);
        if (validationError != null)
            return BadRequest(new { message = validationError });

        if (UserId <= 0) return Unauthorized();

        var (postal, postalError, postalStatus) = await LookupPostalAsync(dto);
        if (postalError != null)
            return StatusCode(postalStatus, new { message = postalError });

        var name = dto.ClinicName!.Trim();
        var email = dto.Email!.Trim().ToLowerInvariant();

        await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var admin = await CurrentAdminAsync();
        if (admin == null) return Unauthorized();
        if (admin.MustChangePassword)
            return Conflict(new { message = "Change your temporary password before creating your clinic." });
        if (!admin.EmailVerified)
            return StatusCode(403, new { message = "Verify your email OTP before creating a clinic." });
        if (admin.HospitalId.HasValue)
            return Conflict(new { message = "This Admin already has a clinic.", clinicId = admin.HospitalId.Value });

        var duplicate = await _context.Hospitals.AnyAsync(x =>
            (x.Name != null && x.Name.ToLower() == name.ToLower()) ||
            (x.Email != null && x.Email.ToLower() == email));
        if (duplicate)
            return Conflict(new { message = "Clinic name or email already exists." });

        var now = DateTime.UtcNow;
        var hospital = new Hospital
        {
            Name = name,
            Email = email,
            Phone = dto.PhoneNumber?.Trim(),
            Address = BuildAddress(dto, postal),
            City = postal!.City,
            State = postal.State,
            District = postal.District,
            Country = postal.Country,
            PostalCode = dto.PostalCode?.Trim(),
            // This is the clinic's administrative status, NOT subscription access.
            // Program.cs must still block operational APIs until activation.
            IsActive = true
        };

        _context.Hospitals.Add(hospital);
        await _context.SaveChangesAsync();

        _context.Branches.Add(new Branch
        {
            HospitalId = hospital.Id,
            Name = "Main Branch",
            Phone = hospital.Phone,
            Email = hospital.Email,
            Address = hospital.Address,
            City = hospital.City,
            District = hospital.District,
            State = hospital.State,
            Country = hospital.Country,
            PostalCode = hospital.PostalCode,
            IsActive = true,
            CreatedAt = now
        });

        admin.HospitalId = hospital.Id;
        // No ClinicSubscription or SubscriptionPurchase is created or activated here.
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return StatusCode(201, new
        {
            message = "Clinic and Main Branch created. Select and pay for a subscription to activate clinic operations.",
            id = hospital.Id,
            clinicId = hospital.Id,
            adminUserId = admin.Id,
            mainBranchCreated = true,
            subscriptionRequired = true,
            subscriptionActive = false,
            onboardingStage = "SubscriptionPending",
            refreshTokenRequired = true
        });
    }

    // GET /api/clinics
    [HttpGet]
    public async Task<IActionResult> GetMine()
    {
        var admin = await CurrentAdminAsync();
        if (admin == null) return Unauthorized();
        if (admin.MustChangePassword)
            return StatusCode(403, new { message = "Change your password before accessing clinic details.", mustChangePassword = true });
        if (!admin.HospitalId.HasValue) return Ok(Array.Empty<object>());

        var data = await _context.Hospitals.AsNoTracking()
            .Where(x => x.Id == admin.HospitalId.Value)
            .Select(x => new
            {
                id = x.Id,
                clinicId = x.Id,
                clinicName = x.Name,
                name = x.Name,
                x.Email,
                phoneNumber = x.Phone,
                x.Address,
                x.City,
                x.State,
                x.District,
                x.Country,
                x.PostalCode,
                x.IsActive,
                x.CreatedAt
            })
            .ToListAsync();

        return Ok(data);
    }

    // GET /api/clinics/{id}
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var admin = await CurrentAdminAsync();
        if (admin == null) return Unauthorized();
        if (admin.MustChangePassword)
            return StatusCode(403, new { message = "Change your password before accessing clinic details.", mustChangePassword = true });
        if (admin.HospitalId != id) return Forbid();

        var clinic = await _context.Hospitals.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        return clinic == null ? NotFound() : Ok(clinic);
    }

    // PUT /api/clinics/{id}
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] CreateClinicDto dto)
    {
        if (dto == null)
            return BadRequest(new { message = "Clinic details are required." });

        var validationError = ValidateClinic(dto);
        if (validationError != null)
            return BadRequest(new { message = validationError });

        var (postal, postalError, postalStatus) = await LookupPostalAsync(dto);
        if (postalError != null)
            return StatusCode(postalStatus, new { message = postalError });

        var admin = await CurrentAdminAsync();
        if (admin == null) return Unauthorized();
        if (admin.MustChangePassword)
            return StatusCode(403, new { message = "Change your password before accessing clinic details.", mustChangePassword = true });
        if (admin.HospitalId != id) return Forbid();

        var clinic = await _context.Hospitals.FirstOrDefaultAsync(x => x.Id == id);
        if (clinic == null) return NotFound();

        var name = dto.ClinicName!.Trim();
        var email = dto.Email!.Trim().ToLowerInvariant();

        var duplicate = await _context.Hospitals.AnyAsync(x => x.Id != id &&
            ((x.Name != null && x.Name.ToLower() == name.ToLower()) ||
             (x.Email != null && x.Email.ToLower() == email)));
        if (duplicate)
            return Conflict(new { message = "Clinic name or email already exists." });

        clinic.Name = name;
        clinic.Email = email;
        clinic.Phone = dto.PhoneNumber?.Trim();
        clinic.Address = BuildAddress(dto, postal);
        clinic.City = postal!.City;
        clinic.State = postal!.State;
        clinic.District = postal!.District;
        clinic.Country = postal!.Country;
        clinic.PostalCode = dto.PostalCode?.Trim();
        clinic.IsActive = dto.IsActive;

        // Keep Main Branch address in sync when it has not been customized separately.
        var mainBranch = await _context.Branches
            .Where(x => x.HospitalId == clinic.Id)
            .OrderBy(x => x.Id)
            .FirstOrDefaultAsync();
        if (mainBranch != null && string.IsNullOrWhiteSpace(mainBranch.Address))
        {
            mainBranch.Address = clinic.Address;
            mainBranch.City = clinic.City;
            mainBranch.State = clinic.State;
            mainBranch.District = clinic.District;
            mainBranch.Country = clinic.Country;
            mainBranch.PostalCode = clinic.PostalCode;
            if (string.IsNullOrWhiteSpace(mainBranch.Phone))
                mainBranch.Phone = clinic.Phone;
            if (string.IsNullOrWhiteSpace(mainBranch.Email))
                mainBranch.Email = clinic.Email;
        }

        await _context.SaveChangesAsync();
        return Ok(new { message = "Clinic updated successfully.", clinicId = clinic.Id });
    }
}


