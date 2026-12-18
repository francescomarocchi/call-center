using CallCenter.Core.Features.Shared.Domain;

namespace CallCenter.Core.Features.Carbodyshops.Infrastructure;

public sealed record GeoPoint(double Latitude, double Longitude);

public sealed record GeocodeResponse(
    bool Success,
    double? Latitude,
    double? Longitude,
    string? Provider,
    string? Accuracy,
    string? Error,
    bool NotFound = false)
{
    public static GeocodeResponse Ok(double latitude, double longitude, string provider, string? accuracy) =>
        new(true, latitude, longitude, provider, accuracy, null);

    public static GeocodeResponse NoMatch(string provider, string error) =>
        new(false, null, null, provider, null, error, NotFound: true);

    public static GeocodeResponse Fail(string provider, string error) =>
        new(false, null, null, provider, null, error);
}

public sealed record RouteResponse(
    bool Success,
    double DistanceKm,
    int DurationMinutes,
    string? Error)
{
    public static RouteResponse Ok(double distanceKm, int durationMinutes) =>
        new(true, Math.Round(distanceKm, 2), Math.Max(1, durationMinutes), null);

    public static RouteResponse Fail(string error) =>
        new(false, 0, 0, error);
}

public interface IGeocodingProvider
{
    Task<GeocodeResponse> GeocodeAsync(PostalAddress address, CancellationToken ct);
}

public interface IRoutingProvider
{
    Task<RouteResponse> GetDrivingRouteAsync(
        GeoPoint origin,
        GeoPoint destination,
        CancellationToken ct);
}
