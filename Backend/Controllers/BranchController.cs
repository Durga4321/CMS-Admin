using AuthDemo.Data;
using AuthDemo.DTOs;
using AuthDemo.Helpers;
using AuthDemo.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Data;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Threading.Tasks;

namespace AuthDemo.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize(Roles = "Admin")]
public class BranchController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<BranchController>? _logger;

    public BranchController(
        AppDbContext context,
        IHttpClientFactory httpClientFactory,
        ILogger<BranchController>? logger = null)
    {
        _context = context;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    private int HospitalId =>
        int.TryParse(User.FindFirstValue("HospitalId"), out var id) ? id : 0;

    private int CurrentUserId =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    private sealed record PostalLocation(string City, string District, string State, string Country);

    private static string? ResolveBranchAddress(string? explicitAddress, PostalLocation location, string? postalCode) =>
        !string.IsNullOrWhiteSpace(explicitAddress)
            ? explicitAddress.Trim()
            : string.Join(", ",
                new[] { location.City, location.District, location.State, location.Country, postalCode?.Trim() }
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase));

    // Resolve the tenant from the current active Admin record rather than trusting
    // an unverified or outdated HospitalId claim alone.
    private async Task<int> GetAuthorizedHospitalIdAsync()
    {
        if (CurrentUserId <= 0) return 0;
        var hospitalId = await _context.Users.AsNoTracking()
            .Where(x => x.Id == CurrentUserId && x.IsActive && x.Role == "Admin")
            .Select(x => x.HospitalId)
            .FirstOrDefaultAsync();
        if (!hospitalId.HasValue || hospitalId.Value <= 0) return 0;
        if (HospitalId > 0 && HospitalId != hospitalId.Value) return 0;
        return hospitalId.Value;
    }

    private async Task<(PostalLocation? Location, string? Error)> LookupPostalCodeAsync(
        string? postalCode,
        string? fallbackCity = null,
        string? fallbackDistrict = null)
    {
        var lookup = await PostalLookupHelper.LookupAsync(
            postalCode,
            _logger,
            HttpContext.RequestAborted,
            fallbackCity,
            fallbackDistrict);

        if (lookup.Location == null)
            return (null, lookup.ErrorMessage);

        var loc = lookup.Location;
        return (new PostalLocation(loc.City, loc.District, loc.State, loc.Country), null);
    }

    // Call only inside a Serializable transaction after locking the Hospital row.
    // The same lock must be used by ALL branch creation/reactivation paths.
    private async Task<(ClinicSubscription? Subscription, int ActiveCount)> GetBranchCapacityAsync(int hospitalId)
    {
        var now = DateTime.UtcNow;
        var subscription = await _context.ClinicSubscriptions.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.Status == "Active" &&
                        x.StartDate <= now && x.EndDate > now && x.IncludesCms &&
                        x.SupersededAt == null)
            .OrderByDescending(x => x.StartDate)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync();
        var count = await _context.Branches.CountAsync(x => x.HospitalId == hospitalId && x.IsActive);
        return (subscription, count);
    }

    private async Task LockHospitalAsync(int hospitalId)
    {
        // Lock the hospital row inside the active MySQL transaction to serialize branch capacity changes.
        await _context.Hospitals
            .FromSqlInterpolated($"SELECT * FROM Hospitals WHERE Id = {hospitalId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync();
    }

    [HttpPost]
    public async Task<IActionResult> CreateBranch([FromBody] BranchDto dto)
    {
        var hospitalId = await GetAuthorizedHospitalIdAsync();
        if (hospitalId <= 0) return BadRequest(new { message = "Create your clinic first or refresh your login." });
        if (dto == null) return BadRequest(new { message = "Branch details are required." });

        var (location, error) = await LookupPostalCodeAsync(dto.PostalCode, dto.City, dto.District);
        if (error != null) return BadRequest(new { message = error });

        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await LockHospitalAsync(hospitalId);
        var (subscription, activeCount) = await GetBranchCapacityAsync(hospitalId);
        if (subscription == null)
            return Conflict(new { message = "An active clinic subscription is required to create branches." });
        if (activeCount >= subscription.PurchasedMaxBranches)
            return Conflict(new
            {
                message = "Active branch limit reached. Upgrade your subscription or deactivate an eligible branch.",
                activeBranches = activeCount,
                maxBranches = subscription.PurchasedMaxBranches
            });

        var branch = new Branch
        {
            HospitalId = hospitalId,
            Name = dto.Name,
            Phone = dto.Phone,
            Email = dto.Email,
            Address = ResolveBranchAddress(dto.Address, location!, dto.PostalCode),
            City = location!.City,
            District = location.District,
            State = location.State,
            Country = location.Country,
            PostalCode = dto.PostalCode?.Trim(),
            IsActive = true
        };

        _context.Branches.Add(branch);
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(branch);
    }

    [HttpGet]
    public async Task<IActionResult> GetBranches()
    {
        var hospitalId = await GetAuthorizedHospitalIdAsync();
        if (hospitalId <= 0) return Forbid();
        return Ok(await _context.Branches.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId)
            .OrderByDescending(x => x.Id).ToListAsync());
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetBranch(int id)
    {
        var hospitalId = await GetAuthorizedHospitalIdAsync();
        if (hospitalId <= 0) return Forbid();
        var branch = await _context.Branches.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == hospitalId);
        return branch == null ? NotFound() : Ok(branch);
    }

    [HttpGet("subscription/capacity")]
    public async Task<IActionResult> GetCapacity()
    {
        var hospitalId = await GetAuthorizedHospitalIdAsync();
        if (hospitalId <= 0) return Forbid();
        var (subscription, activeCount) = await GetBranchCapacityAsync(hospitalId);
        if (subscription == null)
            return Ok(new { subscriptionActive = false, activeBranches = activeCount, availableSlots = 0 });
        return Ok(new
        {
            subscriptionActive = true,
            activeBranches = activeCount,
            maxBranches = subscription.PurchasedMaxBranches,
            availableSlots = Math.Max(0, subscription.PurchasedMaxBranches - activeCount),
            subscriptionId = subscription.Id
        });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateBranch(int id, [FromBody] BranchDto dto)
    {
        var hospitalId = await GetAuthorizedHospitalIdAsync();
        if (hospitalId <= 0) return Forbid();
        if (dto == null) return BadRequest(new { message = "Branch details are required." });
        var branch = await _context.Branches
            .FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == hospitalId);
        if (branch == null) return NotFound();

        var (location, error) = await LookupPostalCodeAsync(dto.PostalCode, dto.City, dto.District);
        if (error != null) return BadRequest(new { message = error });

        branch.Name = dto.Name;
        branch.Phone = dto.Phone;
        branch.Email = dto.Email;
        branch.Address = ResolveBranchAddress(dto.Address, location!, dto.PostalCode);
        branch.City = location!.City;
        branch.District = location.District;
        branch.State = location.State;
        branch.Country = location.Country;
        branch.PostalCode = dto.PostalCode?.Trim();

        await _context.SaveChangesAsync();
        return Ok(branch);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteBranch(int id)
    {
        var hospitalId = await GetAuthorizedHospitalIdAsync();
        if (hospitalId <= 0) return Forbid();
        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await LockHospitalAsync(hospitalId);
        var branch = await _context.Branches
            .FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == hospitalId);
        if (branch == null) return NotFound();
        // The first branch created during onboarding is the Main Branch.
        // Existing Branch model does not expose a reliable IsMainBranch flag;
        // protect the earliest branch in this clinic.
        var mainBranchId = await _context.Branches
            .Where(x => x.HospitalId == hospitalId)
            .OrderBy(x => x.Id).Select(x => x.Id).FirstOrDefaultAsync();
        if (id == mainBranchId)
            return Conflict(new { message = "Main Branch cannot be deactivated." });
        if (!branch.IsActive)
            return Ok(new { message = "Branch is already inactive.", branchId = branch.Id });

        // Prevent orphaning scheduled future appointments before deactivation.
        var today = DateTime.Today;
        var hasFutureAppointments = await _context.Appointments.AsNoTracking()
            .AnyAsync(x => x.HospitalId == hospitalId && x.BranchId == id && x.Date >= today &&
                           x.Status != "Cancelled" && x.Status != "Canceled");
        if (hasFutureAppointments)
            return Conflict(new { message = "This branch has current or future non-cancelled appointments. Reschedule or resolve them before deactivation." });

        branch.IsActive = false;
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { message = "Branch deactivated successfully.", branchId = branch.Id });
    }

    [HttpPut("{id:int}/reactivate")]
    public async Task<IActionResult> ReactivateBranch(int id)
    {
        var hospitalId = await GetAuthorizedHospitalIdAsync();
        if (hospitalId <= 0) return Forbid();
        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await LockHospitalAsync(hospitalId);
        var branch = await _context.Branches
            .FirstOrDefaultAsync(x => x.Id == id && x.HospitalId == hospitalId);
        if (branch == null) return NotFound();
        if (branch.IsActive)
            return Ok(new { message = "Branch is already active.", branchId = branch.Id });

        var (subscription, activeCount) = await GetBranchCapacityAsync(hospitalId);
        if (subscription == null)
            return Conflict(new { message = "An active clinic subscription is required to reactivate branches." });
        if (activeCount >= subscription.PurchasedMaxBranches)
            return Conflict(new
            {
                message = "Active branch limit reached. Upgrade your subscription or deactivate another eligible branch.",
                activeBranches = activeCount,
                maxBranches = subscription.PurchasedMaxBranches
            });

        branch.IsActive = true;
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { message = "Branch reactivated successfully.", branchId = branch.Id });
    }
}
