using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Controllers;

[ApiController]
[Route("api/[controller]")]
public class LocationController : ControllerBase
{
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly ILogger<LocationController>? _logger;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PulseleefCMS/1.0 (+https://pulseleef.com)");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    // Keep the existing constructor compatibility for DI and unit tests.
    public LocationController(AppDbContext context, ILogger<LocationController>? logger = null)
    {
        _ = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger;
    }

    [HttpGet("pincode/{pincode}")]
    public async Task<IActionResult> GetLocation(string pincode, CancellationToken cancellationToken)
    {
        pincode = pincode?.Trim() ?? string.Empty;
        if (pincode.Length != 6 || !pincode.All(char.IsAsciiDigit))
        {
            return BadRequest(new { message = "Enter a valid 6-digit Indian PIN code." });
        }

        // 1. Primary: India Post PIN lookup
        var primary = await TryPostalPinCodeAsync(pincode, cancellationToken);
        if (primary.Payload != null)
        {
            return Ok(primary.Payload);
        }

        // 2. Fallback: OpenStreetMap Nominatim (resilient if India Post TLS/WAF fails)
        var fallback = await TryNominatimAsync(pincode, cancellationToken);
        if (fallback.Payload != null)
        {
            return Ok(fallback.Payload);
        }

        if (primary.NotFound || fallback.NotFound)
        {
            return NotFound(new { message = "No location found for this PIN code.", pincode });
        }

        // 3. Offline fallback: resolve Indian State from PIN prefix so clinic/branch
        // onboarding stays functional with manual Area & City/District entry.
        var fallbackState = ResolveIndianStateByPinPrefix(pincode);
        if (!string.IsNullOrWhiteSpace(fallbackState))
        {
            return Ok(new
            {
                pincode,
                areas = Array.Empty<string>(),
                area = string.Empty,
                city = string.Empty,
                district = string.Empty,
                state = fallbackState,
                country = "India"
            });
        }

        return StatusCode(502, new { message = "Could not connect to postal lookup service." });
    }

    private static string ResolveIndianStateByPinPrefix(string pincode)
    {
        if (pincode.Length < 2 || !int.TryParse(pincode[..2], out var prefix))
            return string.Empty;

        return prefix switch
        {
            11 => "Delhi",
            12 or 13 => "Haryana",
            14 or 15 or 16 => "Punjab",
            17 => "Himachal Pradesh",
            18 or 19 => "Jammu and Kashmir",
            >= 20 and <= 23 or 25 or 27 or 28 => "Uttar Pradesh",
            >= 30 and <= 34 => "Rajasthan",
            >= 36 and <= 39 => "Gujarat",
            >= 40 and <= 44 => "Maharashtra",
            >= 45 and <= 48 => "Madhya Pradesh",
            49 => "Chhattisgarh",
            50 => "Telangana",
            51 or 52 or 53 => "Andhra Pradesh",
            >= 56 and <= 59 => "Karnataka",
            >= 60 and <= 64 => "Tamil Nadu",
            67 or 68 or 69 => "Kerala",
            >= 70 and <= 73 => "West Bengal",
            >= 75 and <= 77 => "Odisha",
            78 => "Assam",
            80 or 84 or 85 => "Bihar",
            _ => string.Empty
        };
    }

    private async Task<(object? Payload, bool NotFound)> TryPostalPinCodeAsync(string pincode, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(
                $"https://api.postalpincode.in/pincode/{pincode}", ct);

            if (!response.IsSuccessStatusCode)
            {
                return (null, false);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() == 0)
            {
                return (null, false);
            }

            var result = document.RootElement[0];
            if (!result.TryGetProperty("PostOffice", out var offices) ||
                offices.ValueKind != JsonValueKind.Array ||
                offices.GetArrayLength() == 0)
            {
                var status = ReadJsonString(result, "Status");
                return (null, string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase));
            }

            var first = offices[0];
            var areas = offices.EnumerateArray()
                .Select(o => ReadJsonString(o, "Name"))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s)
                .ToArray();

            var block = ReadJsonString(first, "Block");
            var city = string.Equals(block, "NA", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(block, "N/A", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : block;

            return (new
            {
                pincode,
                areas,
                area = areas.Length == 1 ? areas[0] : string.Empty,
                city,
                district = ReadJsonString(first, "District"),
                state = ReadJsonString(first, "State"),
                country = ReadJsonString(first, "Country")
            }, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            _logger?.LogWarning(ex, "Primary India Post lookup failed for PIN {Pincode}; falling back to Nominatim.", pincode);
            return (null, false);
        }
    }

    private async Task<(object? Payload, bool NotFound)> TryNominatimAsync(string pincode, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(
                $"https://nominatim.openstreetmap.org/search?postalcode={pincode}&country=India&format=json&addressdetails=1",
                ct);

            if (!response.IsSuccessStatusCode)
            {
                return (null, false);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() == 0)
            {
                return (null, true);
            }

            var areaCandidates = new List<string>();
            string state = string.Empty;
            string city = string.Empty;
            string district = string.Empty;
            string country = "India";

            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (!entry.TryGetProperty("address", out var addr) || addr.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(state))
                    state = ReadJsonString(addr, "state");

                var entryCity = FirstNonEmpty(
                    ReadJsonString(addr, "city"),
                    ReadJsonString(addr, "town"),
                    ReadJsonString(addr, "village"));
                if (string.IsNullOrWhiteSpace(city))
                    city = entryCity;

                if (string.IsNullOrWhiteSpace(district))
                {
                    var stateDistrict = ReadJsonString(addr, "state_district");
                    district = !string.IsNullOrWhiteSpace(entryCity) ? entryCity : stateDistrict;
                }

                var entryCountry = ReadJsonString(addr, "country");
                if (!string.IsNullOrWhiteSpace(entryCountry))
                    country = entryCountry;

                foreach (var key in new[] { "suburb", "neighbourhood", "quarter", "residential", "village", "town", "locality" })
                {
                    var raw = ReadJsonString(addr, key);
                    if (string.IsNullOrWhiteSpace(raw)) continue;

                    var cleaned = Regex.Replace(raw, @"^Ward\s+\d+[A-Za-z]?\s+", string.Empty, RegexOptions.IgnoreCase).Trim();
                    if (!string.IsNullOrWhiteSpace(cleaned))
                        areaCandidates.Add(cleaned);
                    if (!string.Equals(cleaned, raw, StringComparison.OrdinalIgnoreCase))
                        areaCandidates.Add(raw);
                }
            }

            if (areaCandidates.Count == 0 && !string.IsNullOrWhiteSpace(district))
            {
                areaCandidates.Add(district);
            }

            if (string.IsNullOrWhiteSpace(state) && string.IsNullOrWhiteSpace(district) && areaCandidates.Count == 0)
            {
                return (null, true);
            }

            var areas = areaCandidates
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s)
                .ToArray();

            return (new
            {
                pincode,
                areas,
                area = areas.Length == 1 ? areas[0] : string.Empty,
                city,
                district,
                state,
                country
            }, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            _logger?.LogWarning(ex, "Nominatim fallback lookup failed for PIN {Pincode}.", pincode);
            return (null, false);
        }
    }

    private static string ReadJsonString(JsonElement item, string key)
    {
        if (item.ValueKind != JsonValueKind.Object ||
            !item.TryGetProperty(key, out var value) ||
            value.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return value.GetString()?.Trim() ?? string.Empty;
    }

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
}
