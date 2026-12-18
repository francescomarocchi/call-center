using System.Text.Json;
using CallCenter.Core.Features.Carbodyshops.Domain;

namespace CallCenter.Core.Features.Carbodyshops;

public sealed record CarbodyshopDto(
    int Id,
    string Name,
    string? ContactName,
    string? ContactPhone,
    string? ContactEmail,
    string Street,
    string? HouseNumber,
    string City,
    string? Province,
    string? PostalCode,
    string Country,
    string Address,
    double? Latitude,
    double? Longitude,
    string? GeocodingProvider,
    string? GeocodingAccuracy,
    string GeocodingStatus,
    string? GeocodingError,
    DateTime? GeocodedAtUtc,
    bool IsActive,
    string? Notes,
    JsonElement Slots,
    IReadOnlyList<int> InsuranceIds,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record AppointmentSlotDto(
    string Key,
    DateTime StartUtc,
    DateTime EndUtc,
    bool Available,
    string? UnavailableReason);

public sealed record CarbodyshopAvailabilityDto(
    int CarbodyshopId,
    bool IsActive,
    bool IsAvailable,
    IReadOnlyList<AppointmentSlotDto> Slots);

public sealed record EligibleCarbodyshopDto(
    int Id,
    string Name,
    string? ContactName,
    string? ContactPhone,
    string? ContactEmail,
    string Address,
    double Latitude,
    double Longitude,
    double DistanceKm,
    int DurationMinutes,
    bool IsAvailable,
    IReadOnlyList<AppointmentSlotDto> Slots,
    string? Notes);

public sealed record CaseCarbodyshopsResponse(
    int CaseId,
    double? CustomerLatitude,
    double? CustomerLongitude,
    string? CustomerAddress,
    string? GeocodingStatus,
    string? GeocodingError,
    int MaxDistanceKm,
    int? SelectedCarbodyshopId,
    string? SelectedSlotKey,
    bool SelectionStale,
    IReadOnlyList<EligibleCarbodyshopDto> Carbodyshops,
    IReadOnlyList<string> Warnings);

public static class CarbodyshopMapper
{
    public static CarbodyshopDto ToDto(Carbodyshop entity)
    {
        var address = new CallCenter.Core.Features.Shared.Domain.PostalAddress(
            entity.Street,
            entity.HouseNumber,
            entity.City,
            entity.Province,
            entity.PostalCode,
            entity.Country);

        return new CarbodyshopDto(
            entity.Id,
            entity.Name,
            entity.ContactName,
            entity.ContactPhone,
            entity.ContactEmail,
            entity.Street,
            entity.HouseNumber,
            entity.City,
            entity.Province,
            entity.PostalCode,
            entity.Country,
            address.Format(),
            entity.Latitude,
            entity.Longitude,
            entity.GeocodingProvider,
            entity.GeocodingAccuracy,
            entity.GeocodingStatus,
            entity.GeocodingError,
            entity.GeocodedAtUtc,
            entity.IsActive,
            entity.Notes,
            ParseSlotsElement(entity.SlotsJson),
            entity.Insurances.Select(x => x.InsuranceId).OrderBy(x => x).ToList(),
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);
    }

    public static JsonElement ParseSlotsElement(string? slotsJson)
    {
        try
        {
            using var document = JsonDocument.Parse(
                string.IsNullOrWhiteSpace(slotsJson) ? CarbodyshopSlots.DefaultJson : slotsJson);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var fallback = JsonDocument.Parse(CarbodyshopSlots.DefaultJson);
            return fallback.RootElement.Clone();
        }
    }
}
