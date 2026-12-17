using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Helpers;

public sealed record PostalLocationResult(
    string Pincode,
    string[] Areas,
    string Area,
    string City,
    string District,
    string State,
    string Country,
    bool IsAuthoritativeAreaList);

public sealed record PostalLookupResponse(
    PostalLocationResult? Location,
    string? ErrorMessage,
    int StatusCode);

/// <summary>
/// Shared Indian PIN code resolver with primary India Post lookup,
/// OpenStreetMap Nominatim fallback, and PIN-prefix state fallback.
/// </summary>
public static class PostalLookupHelper
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PulseleefCMS/1.0 (+https://pulseleef.com)");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static async Task<PostalLookupResponse> LookupAsync(
        string? rawPincode,
        ILogger? logger = null,
        CancellationToken cancellationToken = default,
        string? fallbackCity = null,
        string? fallbackDistrict = null)
    {
        var pincode = rawPincode?.Trim() ?? string.Empty;
        if (!Regex.IsMatch(pincode, @"^[1-9]\d{5}$"))
        {
            return new PostalLookupResponse(null, "Enter a valid 6-digit Indian PIN code.", 400);
        }

        // 1. Primary: India Post PIN lookup
        var (primary, primaryNotFound) = await TryPostalPinCodeAsync(pincode, logger, cancellationToken);
        if (primary != null)
        {
            return new PostalLookupResponse(primary, null, 200);
        }

        // 2. Fallback: OpenStreetMap Nominatim (works even when India Post cert/WAF fails)
        var (nominatim, nominatimNotFound) = await TryNominatimAsync(pincode, logger, cancellationToken);
        if (nominatim != null)
        {
            return new PostalLookupResponse(nominatim, null, 200);
        }

        if (primaryNotFound || nominatimNotFound)
        {
            return new PostalLookupResponse(null, "No location found for this PIN code.", 404);
        }

        // 3. Offline PIN-prefix state fallback when external postal APIs are unreachable
        var fallbackState = ResolveIndianStateByPinPrefix(pincode);
        if (!string.IsNullOrWhiteSpace(fallbackState))
        {
            var resolvedDistrict = FirstNonEmpty(fallbackDistrict?.Trim(), fallbackCity?.Trim());
            var resolvedCity = FirstNonEmpty(fallbackCity?.Trim(), resolvedDistrict);
            return new PostalLookupResponse(
                new PostalLocationResult(
                    pincode,
                    Array.Empty<string>(),
                    string.Empty,
                    resolvedCity,
                    resolvedDistrict,
                    fallbackState,
                    "India",
                    false),
                null,
                200);
        }

        return new PostalLookupResponse(null, "Could not connect to postal lookup service.", 502);
    }

    private static async Task<(PostalLocationResult? Result, bool NotFound)> TryPostalPinCodeAsync(
        string pincode,
        ILogger? logger,
        CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(
                $"https://api.postalpincode.in/pincode/{pincode}", ct);

            if (!response.IsSuccessStatusCode)
                return (null, false);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() == 0)
                return (null, false);

            var result = document.RootElement[0];
            var status = ReadJsonString(result, "Status");
            if (!result.TryGetProperty("PostOffice", out var offices) ||
                offices.ValueKind != JsonValueKind.Array ||
                offices.GetArrayLength() == 0)
            {
                return (null, string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(status) &&
                !string.Equals(status, "Success", StringComparison.OrdinalIgnoreCase))
            {
                return (null, string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase));
            }

            var first = offices[0];
            var areas = offices.EnumerateArray()
                .Select(o => ReadJsonString(o, "Name"))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s)
                .ToArray();

            var district = ReadJsonString(first, "District");
            var state = ReadJsonString(first, "State");
            var country = ReadJsonString(first, "Country");
            var block = ReadJsonString(first, "Block");
            var city = !string.IsNullOrWhiteSpace(block) &&
                       !string.Equals(block, "NA", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(block, "N/A", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(block, "Not Available", StringComparison.OrdinalIgnoreCase)
                ? block
                : district;

            if (string.IsNullOrWhiteSpace(state) && string.IsNullOrWhiteSpace(district))
                return (null, false);

            return (new PostalLocationResult(
                pincode,
                areas,
                areas.Length == 1 ? areas[0] : string.Empty,
                city,
                district,
                state,
                string.IsNullOrWhiteSpace(country) ? "India" : country,
                true), false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            logger?.LogWarning(ex, "Primary India Post lookup failed for PIN {Pincode}; falling back to Nominatim.", pincode);
            return (null, false);
        }
    }

    private static async Task<(PostalLocationResult? Result, bool NotFound)> TryNominatimAsync(
        string pincode,
        ILogger? logger,
        CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(
                $"https://nominatim.openstreetmap.org/search?postalcode={pincode}&country=India&format=json&addressdetails=1",
                ct);

            if (!response.IsSuccessStatusCode)
                return (null, false);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() == 0)
                return (null, true);

            var areaCandidates = new List<string>();
            var state = string.Empty;
            var city = string.Empty;
            var district = string.Empty;
            var country = "India";

            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (!entry.TryGetProperty("address", out var addr) || addr.ValueKind != JsonValueKind.Object)
                    continue;

                if (string.IsNullOrWhiteSpace(state))
                    state = ReadJsonString(addr, "state");

                var entryCity = FirstNonEmpty(
                    ReadJsonString(addr, "city"),
                    ReadJsonString(addr, "town"),
                    ReadJsonString(addr, "village"));
                if (string.IsNullOrWhiteSpace(city))
                    city = entryCity;

                var stateDistrict = ReadJsonString(addr, "state_district");
                if (string.IsNullOrWhiteSpace(district))
                    district = FirstNonEmpty(entryCity, stateDistrict);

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

            if (string.IsNullOrWhiteSpace(city) && !string.IsNullOrWhiteSpace(district))
                city = district;

            if (areaCandidates.Count == 0 && !string.IsNullOrWhiteSpace(district))
                areaCandidates.Add(district);

            if (string.IsNullOrWhiteSpace(state) && string.IsNullOrWhiteSpace(district) && areaCandidates.Count == 0)
                return (null, true);

            var areas = areaCandidates
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s)
                .ToArray();

            return (new PostalLocationResult(
                pincode,
                areas,
                areas.Length == 1 ? areas[0] : string.Empty,
                city,
                district,
                state,
                country,
                false), false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            logger?.LogWarning(ex, "Nominatim fallback lookup failed for PIN {Pincode}.", pincode);
            return (null, false);
        }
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

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
}
