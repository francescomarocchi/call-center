using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;

namespace CallCenter.Core.Features.Carbodyshops.Infrastructure;

public static class CaseAddressService
{
    public static PostalAddress? GetStructuredAddress(CaseFile entity)
    {
        if (string.IsNullOrWhiteSpace(entity.AddressStreet) &&
            string.IsNullOrWhiteSpace(entity.AddressCity))
        {
            return null;
        }

        return new PostalAddress(
            entity.AddressStreet?.Trim() ?? string.Empty,
            string.IsNullOrWhiteSpace(entity.AddressHouseNumber) ? null : entity.AddressHouseNumber.Trim(),
            entity.AddressCity?.Trim() ?? string.Empty,
            string.IsNullOrWhiteSpace(entity.AddressProvince) ? null : entity.AddressProvince.Trim(),
            string.IsNullOrWhiteSpace(entity.AddressPostalCode) ? null : entity.AddressPostalCode.Trim(),
            entity.AddressCountry?.Trim() ?? string.Empty);
    }

    public static PostalAddress GetGeocodingAddress(CaseFile entity)
    {
        var structured = GetStructuredAddress(entity);
        if (structured is not null && !string.IsNullOrWhiteSpace(structured.Street))
        {
            return structured;
        }

        if (!string.IsNullOrWhiteSpace(entity.Address))
        {
            return new PostalAddress(entity.Address.Trim(), null, string.Empty, null, null, string.Empty);
        }

        return structured ?? new PostalAddress(string.Empty, null, string.Empty, null, null, string.Empty);
    }

    public static string? FormatCustomerAddress(CaseFile entity)
    {
        var structured = GetStructuredAddress(entity);
        if (structured is not null && !string.IsNullOrWhiteSpace(structured.Street))
        {
            return structured.Format();
        }

        return entity.Address;
    }

    public static PostalAddress ApplyStructuredAddress(CaseFile entity, PostalAddress address)
    {
        var normalized = new PostalAddress(
            address.Street.Trim(),
            string.IsNullOrWhiteSpace(address.HouseNumber) ? null : address.HouseNumber.Trim(),
            address.City.Trim(),
            string.IsNullOrWhiteSpace(address.Province) ? null : address.Province.Trim(),
            string.IsNullOrWhiteSpace(address.PostalCode) ? null : address.PostalCode.Trim(),
            string.IsNullOrWhiteSpace(address.Country) ? "Italia" : address.Country.Trim());

        entity.AddressStreet = normalized.Street;
        entity.AddressHouseNumber = normalized.HouseNumber;
        entity.AddressCity = normalized.City;
        entity.AddressProvince = normalized.Province;
        entity.AddressPostalCode = normalized.PostalCode;
        entity.AddressCountry = normalized.Country;
        entity.Address = normalized.Format();
        return normalized;
    }

    public static async Task<GeocodeResponse> GeocodeAndApplyAsync(
        CaseFile entity,
        PostalAddress address,
        IGeocodingProvider geocoder,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var response = await SafeGeocodeAsync(geocoder, address, ct);
        ApplyGeocodeResponse(entity, response, nowUtc);
        return response;
    }

    public static async Task<GeocodeResponse?> EnsureCaseGeocodedAsync(
        CaseFile entity,
        IGeocodingProvider geocoder,
        DateTime nowUtc,
        CancellationToken ct)
    {
        if (entity.Latitude is not null && entity.Longitude is not null)
        {
            return null;
        }

        var address = GetGeocodingAddress(entity);
        if (string.IsNullOrWhiteSpace(address.Street) && string.IsNullOrWhiteSpace(address.City))
        {
            return null;
        }

        var response = await SafeGeocodeAsync(geocoder, address, ct);
        ApplyGeocodeResponse(entity, response, nowUtc);
        return response;
    }

    public static void ApplyGeocodeResponse(
        CaseFile entity,
        GeocodeResponse response,
        DateTime nowUtc)
    {
        entity.GeocodingProvider = response.Provider;
        entity.GeocodingAccuracy = response.Accuracy;
        entity.GeocodingError = response.Error is { Length: > 300 }
            ? response.Error[..300]
            : response.Error;
        entity.GeocodedAtUtc = nowUtc;

        if (response.Success && response.Latitude is not null && response.Longitude is not null)
        {
            entity.Latitude = response.Latitude;
            entity.Longitude = response.Longitude;
            entity.GeocodingStatus = GeocodingStatuses.Success;
            return;
        }

        entity.Latitude = null;
        entity.Longitude = null;
        entity.GeocodingStatus = response.NotFound
            ? GeocodingStatuses.NotFound
            : string.Equals(response.Provider, "Disabled", StringComparison.OrdinalIgnoreCase)
                ? GeocodingStatuses.Disabled
                : GeocodingStatuses.Failed;
    }

    public static async Task<GeocodeResponse> SafeGeocodeAsync(
        IGeocodingProvider geocoder,
        PostalAddress address,
        CancellationToken ct)
    {
        try
        {
            return await geocoder.GeocodeAsync(address, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return GeocodeResponse.Fail("Unknown", "Geocoding request timed out.");
        }
        catch (Exception ex)
        {
            return GeocodeResponse.Fail("Unknown", ex.Message);
        }
    }

    public static async Task<RouteResponse> SafeRouteAsync(
        IRoutingProvider router,
        GeoPoint origin,
        GeoPoint destination,
        CancellationToken ct)
    {
        try
        {
            return await router.GetDrivingRouteAsync(origin, destination, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return RouteResponse.Fail("Routing request timed out.");
        }
        catch (Exception ex)
        {
            return RouteResponse.Fail(ex.Message);
        }
    }

    public static GeoPoint? GetGeoPoint(double? latitude, double? longitude) =>
        latitude is not null && longitude is not null
            ? new GeoPoint(latitude.Value, longitude.Value)
            : null;
}
