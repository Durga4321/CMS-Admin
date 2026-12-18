using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class LocationController : ControllerBase
{
    private readonly ILogger<LocationController>? _logger;

    // Keep constructor compatibility for DI and unit tests.
    public LocationController(AppDbContext context, ILogger<LocationController>? logger = null)
    {
        _ = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger;
    }

    [HttpGet("pincode/{pincode}")]
    public async Task<IActionResult> GetLocation(string pincode, CancellationToken cancellationToken)
    {
        var lookup = await PostalLookupHelper.LookupAsync(pincode, _logger, cancellationToken);
        if (lookup.Location == null)
        {
            return StatusCode(lookup.StatusCode, new { message = lookup.ErrorMessage, pincode = pincode?.Trim() });
        }

        var result = lookup.Location;
        return Ok(new
        {
            pincode = result.Pincode,
            areas = result.Areas,
            area = result.Area,
            city = result.City,
            district = result.District,
            state = result.State,
            country = result.Country
        });
    }
}
