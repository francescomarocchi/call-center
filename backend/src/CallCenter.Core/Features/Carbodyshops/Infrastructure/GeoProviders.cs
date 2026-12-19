using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CallCenter.Core.Features.Shared.Domain;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Features.Carbodyshops.Infrastructure;

public sealed class GeocodingOptions
{
    public const string SectionName = "Geocoding";

    /// <summary>Nominatim or Disabled.</summary>
    public string Provider { get; set; } = "Nominatim";
    public string BaseUrl { get; set; } = "https://nominatim.openstreetmap.org";
    public string UserAgent { get; set; } = "MyCarSafeCallCenter/1.0";
    public string? Email { get; set; }
    public string AcceptLanguage { get; set; } = "it";
    public int TimeoutSeconds { get; set; } = 10;
}

public sealed class RoutingOptions
{
    public const string SectionName = "Routing";

    /// <summary>Osrm, OpenRouteService, Demo or Disabled.</summary>
    public string Provider { get; set; } = "Osrm";
    public string BaseUrl { get; set; } = "https://router.project-osrm.org";
    public string ApiKey { get; set; } = string.Empty;
    public string Profile { get; set; } = "driving";
    public string UserAgent { get; set; } = "MyCarSafeCallCenter/1.0";
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// Dev/demo-only synthetic routing knobs (Routing:Provider=Demo).
    /// Never used by the default production providers.
    /// </summary>
    public double DemoRoadFactor { get; set; } = 1.3;
    public double DemoAverageSpeedKmh { get; set; } = 35;
}

/// <summary>
/// Deterministic offline routing for local demos when public OSRM is blocked
/// or unreachable. It is opt-in via Routing:Provider=Demo and approximates a
/// driving route from the great-circle distance with a road factor and average
/// urban speed. Never enable it in production.
/// </summary>
public sealed class DemoRoutingProvider(IOptions<RoutingOptions> options) : IRoutingProvider
{
    public Task<RouteResponse> GetDrivingRouteAsync(
        GeoPoint origin,
        GeoPoint destination,
        CancellationToken ct)
    {
        var roadFactor = Math.Clamp(options.Value.DemoRoadFactor, 1.0, 3.0);
        var speedKmh = Math.Clamp(options.Value.DemoAverageSpeedKmh, 5, 130);
        var straightKm = HaversineKm(origin, destination);
        var distanceKm = Math.Round(Math.Max(0.2, straightKm * roadFactor), 2);
        var minutes = (int)Math.Ceiling(distanceKm / speedKmh * 60.0);
        return Task.FromResult(RouteResponse.Ok(distanceKm, Math.Max(1, minutes)));
    }

    internal static double HaversineKm(GeoPoint a, GeoPoint b)
    {
        const double earthRadiusKm = 6371.0;
        var lat1 = a.Latitude * Math.PI / 180.0;
        var lat2 = b.Latitude * Math.PI / 180.0;
        var dLat = (b.Latitude - a.Latitude) * Math.PI / 180.0;
        var dLon = (b.Longitude - a.Longitude) * Math.PI / 180.0;
        var sinLat = Math.Sin(dLat / 2);
        var sinLon = Math.Sin(dLon / 2);
        var h = sinLat * sinLat + Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon;
        return 2 * earthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}

public sealed class DisabledGeocodingProvider : IGeocodingProvider
{
    public Task<GeocodeResponse> GeocodeAsync(PostalAddress address, CancellationToken ct) =>
        Task.FromResult(GeocodeResponse.Fail("Disabled", "Geocoding provider is disabled."));
}

public sealed class DisabledRoutingProvider : IRoutingProvider
{
    public Task<RouteResponse> GetDrivingRouteAsync(
        GeoPoint origin,
        GeoPoint destination,
        CancellationToken ct) =>
        Task.FromResult(RouteResponse.Fail("Routing provider is disabled."));
}

/// <summary>
/// OpenStreetMap Nominatim geocoder. Public Nominatim asks for a real
/// User-Agent and at most one request per second; this provider serializes and
/// spaces requests accordingly. Configure a private instance for production
/// load.
/// </summary>
public sealed class NominatimGeocodingProvider : IGeocodingProvider
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _lastRequestUtc = DateTime.MinValue;

    private readonly HttpClient _http;
    private readonly GeocodingOptions _options;
    private readonly ILogger<NominatimGeocodingProvider> _logger;

    public NominatimGeocodingProvider(
        HttpClient http,
        IOptions<GeocodingOptions> options,
        ILogger<NominatimGeocodingProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<GeocodeResponse> GeocodeAsync(PostalAddress address, CancellationToken ct)
    {
        var query = address.Format();
        if (string.IsNullOrWhiteSpace(query))
        {
            return GeocodeResponse.NoMatch("Nominatim", "Address is empty.");
        }

        var parameters = new List<KeyValuePair<string, string>>
        {
            new("format", "jsonv2"),
            new("limit", "1"),
            new("addressdetails", "1"),
            new("q", query),
        };
        if (!string.IsNullOrWhiteSpace(_options.AcceptLanguage))
        {
            parameters.Add(new("accept-language", _options.AcceptLanguage));
        }
        if (!string.IsNullOrWhiteSpace(_options.Email))
        {
            parameters.Add(new("email", _options.Email));
        }

        var baseUrl = _options.BaseUrl.TrimEnd('/');
        var url = $"{baseUrl}/search?{string.Join("&", parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"))}";

        await Gate.WaitAsync(ct);
        try
        {
            var elapsed = DateTime.UtcNow - _lastRequestUtc;
            if (elapsed < TimeSpan.FromSeconds(1))
            {
                await Task.Delay(TimeSpan.FromSeconds(1) - elapsed, ct);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd(string.IsNullOrWhiteSpace(_options.UserAgent)
                ? "MyCarSafeCallCenter/1.0"
                : _options.UserAgent);
            request.Headers.Accept.ParseAdd("application/json");

            using var response = await _http.SendAsync(request, ct);
            _lastRequestUtc = DateTime.UtcNow;
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = $"Nominatim returned {(int)response.StatusCode}.";
                _logger.LogWarning("Geocoding failed for '{Query}': {Error}", query, error);
                return GeocodeResponse.Fail("Nominatim", error);
            }

            return ParseNominatimResponse(body, query);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return GeocodeResponse.Fail("Nominatim", "Nominatim request timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Geocoding failed for '{Query}'.", query);
            return GeocodeResponse.Fail("Nominatim", Truncate(ex.Message));
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static GeocodeResponse ParseNominatimResponse(string body, string query)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() == 0)
            {
                return GeocodeResponse.NoMatch("Nominatim", $"No geocoding result for '{query}'.");
            }

            var first = document.RootElement[0];
            if (!TryGetDouble(first, "lat", out var lat) ||
                !TryGetDouble(first, "lon", out var lon))
            {
                return GeocodeResponse.Fail("Nominatim", "Nominatim response did not contain coordinates.");
            }

            string? accuracy = null;
            if (first.TryGetProperty("type", out var typeElement) &&
                typeElement.ValueKind == JsonValueKind.String)
            {
                accuracy = typeElement.GetString();
            }
            else if (first.TryGetProperty("class", out var classElement) &&
                     classElement.ValueKind == JsonValueKind.String)
            {
                accuracy = classElement.GetString();
            }

            return GeocodeResponse.Ok(lat, lon, "Nominatim", accuracy);
        }
        catch (JsonException ex)
        {
            return GeocodeResponse.Fail("Nominatim", Truncate($"Invalid Nominatim response: {ex.Message}"));
        }
    }

    private static bool TryGetDouble(JsonElement element, string property, out double value)
    {
        value = 0;
        if (!element.TryGetProperty(property, out var raw))
        {
            return false;
        }

        if (raw.ValueKind == JsonValueKind.Number)
        {
            return raw.TryGetDouble(out value);
        }

        return raw.ValueKind == JsonValueKind.String &&
               double.TryParse(raw.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string Truncate(string value) =>
        value.Length <= 300 ? value : value[..300];
}

/// <summary>
/// Public OSRM demo server or a self-hosted OSRM instance. Returns driving
/// road distance (km) and duration (minutes), never straight-line distance.
/// </summary>
public sealed class OsrmRoutingProvider : IRoutingProvider
{
    private readonly HttpClient _http;
    private readonly RoutingOptions _options;
    private readonly ILogger<OsrmRoutingProvider> _logger;

    public OsrmRoutingProvider(
        HttpClient http,
        IOptions<RoutingOptions> options,
        ILogger<OsrmRoutingProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<RouteResponse> GetDrivingRouteAsync(
        GeoPoint origin,
        GeoPoint destination,
        CancellationToken ct)
    {
        var profile = string.IsNullOrWhiteSpace(_options.Profile) ? "driving" : _options.Profile.Trim();
        var baseUrl = _options.BaseUrl.TrimEnd('/');
        var coords = string.Create(
            CultureInfo.InvariantCulture,
            $"{origin.Longitude},{origin.Latitude};{destination.Longitude},{destination.Latitude}");
        var url = $"{baseUrl}/route/v1/{Uri.EscapeDataString(profile)}/{coords}" +
                  "?overview=false&alternatives=false&steps=false";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/json");
            // Public OSRM rejects requests without a User-Agent (HTTP 403).
            var userAgent = string.IsNullOrWhiteSpace(_options.UserAgent)
                ? "MyCarSafeCallCenter/1.0"
                : _options.UserAgent.Trim();
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            using var response = await _http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = $"OSRM returned {(int)response.StatusCode}.";
                _logger.LogWarning("Routing failed: {Error}", error);
                return RouteResponse.Fail(error);
            }

            return ParseOsrmResponse(body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return RouteResponse.Fail("OSRM request timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Routing failed.");
            return RouteResponse.Fail(Truncate(ex.Message));
        }
    }

    internal static RouteResponse ParseOsrmResponse(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (!root.TryGetProperty("code", out var code) ||
                !string.Equals(code.GetString(), "Ok", StringComparison.OrdinalIgnoreCase))
            {
                return RouteResponse.Fail("OSRM did not return a route.");
            }

            if (!root.TryGetProperty("routes", out var routes) ||
                routes.ValueKind != JsonValueKind.Array ||
                routes.GetArrayLength() == 0)
            {
                return RouteResponse.Fail("OSRM returned no routes.");
            }

            var route = routes[0];
            if (!TryGetNumber(route, "distance", out var meters) ||
                !TryGetNumber(route, "duration", out var seconds))
            {
                return RouteResponse.Fail("OSRM route is missing distance or duration.");
            }

            return RouteResponse.Ok(meters / 1000.0, (int)Math.Ceiling(seconds / 60.0));
        }
        catch (JsonException ex)
        {
            return RouteResponse.Fail(Truncate($"Invalid OSRM response: {ex.Message}"));
        }
    }

    private static bool TryGetNumber(JsonElement element, string property, out double value)
    {
        value = 0;
        return element.TryGetProperty(property, out var raw) &&
               raw.ValueKind == JsonValueKind.Number &&
               raw.TryGetDouble(out value);
    }

    private static string Truncate(string value) =>
        value.Length <= 300 ? value : value[..300];
}

/// <summary>
/// OpenRouteService driving directions. API key is passed via config/env.
/// </summary>
public sealed class OpenRouteServiceRoutingProvider : IRoutingProvider
{
    private readonly HttpClient _http;
    private readonly RoutingOptions _options;
    private readonly ILogger<OpenRouteServiceRoutingProvider> _logger;

    public OpenRouteServiceRoutingProvider(
        HttpClient http,
        IOptions<RoutingOptions> options,
        ILogger<OpenRouteServiceRoutingProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<RouteResponse> GetDrivingRouteAsync(
        GeoPoint origin,
        GeoPoint destination,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            return RouteResponse.Fail("OpenRouteService API key is not configured.");
        }

        var profile = string.IsNullOrWhiteSpace(_options.Profile)
            ? "driving-car"
            : _options.Profile.Trim();
        var baseUrl = _options.BaseUrl.TrimEnd('/');
        var url = $"{baseUrl}/v2/directions/{Uri.EscapeDataString(profile)}";
        var payload = JsonSerializer.Serialize(new
        {
            coordinates = new[]
            {
                new[] { origin.Longitude, origin.Latitude },
                new[] { destination.Longitude, destination.Latitude },
            },
            instructions = false,
        });

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey.Trim());
            request.Headers.Accept.ParseAdd("application/json");
            var userAgent = string.IsNullOrWhiteSpace(_options.UserAgent)
                ? "MyCarSafeCallCenter/1.0"
                : _options.UserAgent.Trim();
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);

            using var response = await _http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = $"OpenRouteService returned {(int)response.StatusCode}.";
                _logger.LogWarning("Routing failed: {Error}", error);
                return RouteResponse.Fail(error);
            }

            return ParseOpenRouteServiceResponse(body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return RouteResponse.Fail("OpenRouteService request timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Routing failed.");
            return RouteResponse.Fail(Truncate(ex.Message));
        }
    }

    internal static RouteResponse ParseOpenRouteServiceResponse(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            JsonElement summary;
            if (root.TryGetProperty("routes", out var routes) &&
                routes.ValueKind == JsonValueKind.Array &&
                routes.GetArrayLength() > 0 &&
                routes[0].TryGetProperty("summary", out summary))
            {
                // already selected
            }
            else if (root.TryGetProperty("features", out var features) &&
                     features.ValueKind == JsonValueKind.Array &&
                     features.GetArrayLength() > 0 &&
                     features[0].TryGetProperty("properties", out var properties) &&
                     properties.TryGetProperty("summary", out summary))
            {
                // already selected
            }
            else
            {
                return RouteResponse.Fail("OpenRouteService returned no route.");
            }

            if (!summary.TryGetProperty("distance", out var distanceElement) ||
                !summary.TryGetProperty("duration", out var durationElement) ||
                distanceElement.ValueKind != JsonValueKind.Number ||
                durationElement.ValueKind != JsonValueKind.Number)
            {
                return RouteResponse.Fail("OpenRouteService route is missing distance or duration.");
            }

            var meters = distanceElement.GetDouble();
            var seconds = durationElement.GetDouble();
            return RouteResponse.Ok(meters / 1000.0, (int)Math.Ceiling(seconds / 60.0));
        }
        catch (JsonException ex)
        {
            return RouteResponse.Fail(Truncate($"Invalid OpenRouteService response: {ex.Message}"));
        }
    }

    private static string Truncate(string value) =>
        value.Length <= 300 ? value : value[..300];
}
