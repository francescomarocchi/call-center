using System.Text.Json;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Carbodyshops.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Carbodyshops;

public sealed record CarbodyshopRequest(
    string? Name,
    string? ContactName,
    string? ContactPhone,
    string? ContactEmail,
    string? Street,
    string? HouseNumber,
    string? City,
    string? Province,
    string? PostalCode,
    string? Country,
    bool? IsActive,
    string? Notes,
    List<int>? InsuranceIds,
    JsonElement? Slots);

/// <summary>
/// Carbodyshop CRUD from Settings (open to any authenticated operator for now).
/// Addresses are geocoded server-side on save; geocoding failures are stored
/// as metadata instead of losing the configuration.
/// </summary>
public static class ManageCarbodyshops
{
    public static async Task<IResult> List(
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        if (await OperatorContext.FindAsync(db, user.Sub, ct) is null)
        {
            return NotActivated();
        }

        var shops = await db.Carbodyshops
            .AsNoTracking()
            .Include(x => x.Insurances)
            .OrderBy(x => x.Name)
            .ToListAsync(ct);

        return Results.Ok(shops.Select(CarbodyshopMapper.ToDto).ToList());
    }

    public static async Task<IResult> Get(
        int id,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        if (await OperatorContext.FindAsync(db, user.Sub, ct) is null)
        {
            return NotActivated();
        }

        var shop = await db.Carbodyshops
            .AsNoTracking()
            .Include(x => x.Insurances)
            .SingleOrDefaultAsync(x => x.Id == id, ct);

        return shop is null ? Results.NotFound() : Results.Ok(CarbodyshopMapper.ToDto(shop));
    }

    public static async Task<IResult> Create(
        CarbodyshopRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        IGeocodingProvider geocoder,
        CancellationToken ct)
    {
        if (await OperatorContext.FindAsync(db, user.Sub, ct) is null)
        {
            return NotActivated();
        }

        var normalized = Validate(request, out var errors, out var insuranceIds);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var insurances = await db.Insurances
            .Where(x => insuranceIds.Contains(x.Id))
            .ToListAsync(ct);
        if (insurances.Count != insuranceIds.Count)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["insuranceIds"] = ["One or more insurance companies do not exist."],
            });
        }

        var now = DateTime.UtcNow;
        var address = new PostalAddress(
            normalized.Street,
            normalized.HouseNumber,
            normalized.City,
            normalized.Province,
            normalized.PostalCode,
            normalized.Country);

        var entity = new Carbodyshop
        {
            Name = normalized.Name,
            ContactName = normalized.ContactName,
            ContactPhone = normalized.ContactPhone,
            ContactEmail = normalized.ContactEmail,
            Street = normalized.Street,
            HouseNumber = normalized.HouseNumber,
            City = normalized.City,
            Province = normalized.Province,
            PostalCode = normalized.PostalCode,
            Country = normalized.Country,
            IsActive = normalized.IsActive,
            Notes = normalized.Notes,
            SlotsJson = normalized.SlotsJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        var geocode = await CaseAddressService.SafeGeocodeAsync(geocoder, address, ct);
        ApplyGeocode(entity, geocode, now);

        foreach (var insurance in insurances)
        {
            entity.Insurances.Add(new CarbodyshopInsurance
            {
                Carbodyshop = entity,
                Insurance = insurance,
                InsuranceId = insurance.Id,
            });
        }

        db.Carbodyshops.Add(entity);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/api/carbodyshops/{entity.Id}", CarbodyshopMapper.ToDto(entity));
    }

    public static async Task<IResult> Update(
        int id,
        CarbodyshopRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        IGeocodingProvider geocoder,
        CancellationToken ct)
    {
        if (await OperatorContext.FindAsync(db, user.Sub, ct) is null)
        {
            return NotActivated();
        }

        var entity = await db.Carbodyshops
            .Include(x => x.Insurances)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
        {
            return Results.NotFound();
        }

        var normalized = Validate(request, out var errors, out var insuranceIds);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var insurances = await db.Insurances
            .Where(x => insuranceIds.Contains(x.Id))
            .ToListAsync(ct);
        if (insurances.Count != insuranceIds.Count)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["insuranceIds"] = ["One or more insurance companies do not exist."],
            });
        }

        var addressChanged =
            !string.Equals(entity.Street, normalized.Street, StringComparison.Ordinal) ||
            !string.Equals(entity.HouseNumber, normalized.HouseNumber, StringComparison.Ordinal) ||
            !string.Equals(entity.City, normalized.City, StringComparison.Ordinal) ||
            !string.Equals(entity.Province, normalized.Province, StringComparison.Ordinal) ||
            !string.Equals(entity.PostalCode, normalized.PostalCode, StringComparison.Ordinal) ||
            !string.Equals(entity.Country, normalized.Country, StringComparison.Ordinal);
        var becameInactive = entity.IsActive && !normalized.IsActive;
        var insuranceChanged =
            entity.Insurances.Select(x => x.InsuranceId).OrderBy(x => x).SequenceEqual(
                insuranceIds.OrderBy(x => x));

        var now = DateTime.UtcNow;
        entity.Name = normalized.Name;
        entity.ContactName = normalized.ContactName;
        entity.ContactPhone = normalized.ContactPhone;
        entity.ContactEmail = normalized.ContactEmail;
        entity.Street = normalized.Street;
        entity.HouseNumber = normalized.HouseNumber;
        entity.City = normalized.City;
        entity.Province = normalized.Province;
        entity.PostalCode = normalized.PostalCode;
        entity.Country = normalized.Country;
        entity.IsActive = normalized.IsActive;
        entity.Notes = normalized.Notes;
        entity.SlotsJson = normalized.SlotsJson;
        entity.UpdatedAtUtc = now;

        if (addressChanged || entity.Latitude is null || entity.Longitude is null)
        {
            var address = new PostalAddress(
                entity.Street,
                entity.HouseNumber,
                entity.City,
                entity.Province,
                entity.PostalCode,
                entity.Country);
            var geocode = await CaseAddressService.SafeGeocodeAsync(geocoder, address, ct);
            ApplyGeocode(entity, geocode, now);
        }

        var desiredInsuranceIds = insuranceIds.ToHashSet();
        foreach (var removed in entity.Insurances
                     .Where(x => !desiredInsuranceIds.Contains(x.InsuranceId))
                     .ToList())
        {
            entity.Insurances.Remove(removed);
            db.CarbodyshopInsurances.Remove(removed);
        }
        foreach (var insurance in insurances.Where(x => entity.Insurances.All(link => link.InsuranceId != x.Id)))
        {
            entity.Insurances.Add(new CarbodyshopInsurance
            {
                CarbodyshopId = entity.Id,
                InsuranceId = insurance.Id,
            });
        }

        if (addressChanged || becameInactive || insuranceChanged)
        {
            var staged = await db.Cases
                .Where(x => x.CarbodyshopId == id && x.Status != CaseStatus.Closed)
                .ToListAsync(ct);
            foreach (var caseFile in staged)
            {
                caseFile.WorkshopSelectionStale = true;
                caseFile.UpdatedAtUtc = now;
            }
        }

        await db.SaveChangesAsync(ct);

        var dto = await db.Carbodyshops
            .AsNoTracking()
            .Include(x => x.Insurances)
            .SingleAsync(x => x.Id == entity.Id, ct);
        return Results.Ok(CarbodyshopMapper.ToDto(dto));
    }

    public static async Task<IResult> Delete(
        int id,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        if (await OperatorContext.FindAsync(db, user.Sub, ct) is null)
        {
            return NotActivated();
        }

        var entity = await db.Carbodyshops.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
        {
            return Results.NotFound();
        }

        var now = DateTime.UtcNow;
        var staged = await db.Cases
            .Where(x => x.CarbodyshopId == id && x.Status != CaseStatus.Closed)
            .ToListAsync(ct);
        foreach (var caseFile in staged)
        {
            caseFile.CarbodyshopId = null;
            caseFile.WorkshopSelectionStale = true;
            caseFile.UpdatedAtUtc = now;
        }

        db.Carbodyshops.Remove(entity);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    public static async Task<IResult> Availability(
        int id,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        if (await OperatorContext.FindAsync(db, user.Sub, ct) is null)
        {
            return NotActivated();
        }

        var shop = await db.Carbodyshops.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (shop is null)
        {
            return Results.NotFound();
        }

        var now = DateTime.UtcNow;
        if (!CarbodyshopSlots.TryParse(shop.SlotsJson, out var definition, out _) ||
            definition is null)
        {
            return Results.Ok(new CarbodyshopAvailabilityDto(id, shop.IsActive, false, []));
        }

        var occupied = await db.CarbodyshopAppointments
            .AsNoTracking()
            .Where(x => x.CarbodyshopId == id && x.SlotEndUtc > now)
            .Select(x => new { x.SlotStartUtc, x.SlotEndUtc })
            .ToListAsync(ct);

        var slots = CarbodyshopSlots
            .GetAvailability(
                definition,
                occupied.Select(x => (x.SlotStartUtc, x.SlotEndUtc)),
                now)
            .Select(x => new AppointmentSlotDto(
                x.Key,
                x.StartUtc,
                x.EndUtc,
                x.Available,
                x.UnavailableReason))
            .ToList();

        var available = shop.IsActive && slots.Any(x => x.Available);
        return Results.Ok(new CarbodyshopAvailabilityDto(id, shop.IsActive, available, slots));
    }

    private sealed record NormalizedCarbodyshop(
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
        bool IsActive,
        string? Notes,
        string SlotsJson);

    private static NormalizedCarbodyshop Validate(
        CarbodyshopRequest request,
        out Dictionary<string, string[]> errors,
        out List<int> insuranceIds)
    {
        errors = [];
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128)
        {
            errors["name"] = ["Name is required and cannot exceed 128 characters."];
        }

        var street = request.Street?.Trim();
        if (string.IsNullOrWhiteSpace(street) || street.Length > 256)
        {
            errors["street"] = ["Street is required and cannot exceed 256 characters."];
        }

        var city = request.City?.Trim();
        if (string.IsNullOrWhiteSpace(city) || city.Length > 128)
        {
            errors["city"] = ["City is required and cannot exceed 128 characters."];
        }

        var houseNumber = Clean(request.HouseNumber);
        var province = Clean(request.Province);
        var postalCode = Clean(request.PostalCode);
        var country = Clean(request.Country) ?? "Italia";
        if (houseNumber is { Length: > 32 }) errors["houseNumber"] = ["House number cannot exceed 32 characters."];
        if (province is { Length: > 64 }) errors["province"] = ["Province cannot exceed 64 characters."];
        if (postalCode is { Length: > 16 }) errors["postalCode"] = ["Postal code cannot exceed 16 characters."];
        if (country.Length > 64) errors["country"] = ["Country cannot exceed 64 characters."];

        var contactName = Clean(request.ContactName);
        var contactPhone = Clean(request.ContactPhone);
        var contactEmail = Clean(request.ContactEmail);
        if (contactName is { Length: > 128 }) errors["contactName"] = ["Contact name cannot exceed 128 characters."];
        if (contactPhone is { Length: > AppLimits.MaxPhoneLength }) errors["contactPhone"] = ["Contact phone cannot exceed 32 characters."];
        if (contactEmail is { Length: > 256 }) errors["contactEmail"] = ["Contact email cannot exceed 256 characters."];

        var notes = Clean(request.Notes);
        if (notes is { Length: > AppLimits.MaxNoteLength }) errors["notes"] = ["Notes cannot exceed 2000 characters."];

        insuranceIds = (request.InsuranceIds ?? []).Distinct().ToList();
        if (insuranceIds.Any(x => x <= 0))
        {
            errors["insuranceIds"] = ["Insurance ids must be positive."];
        }

        var slotsJson = CarbodyshopSlots.DefaultJson;
        if (!CarbodyshopSlots.TryValidate(request.Slots, out slotsJson, out var slotErrors))
        {
            errors["slots"] = slotErrors.ToArray();
            slotsJson = CarbodyshopSlots.DefaultJson;
        }

        return new NormalizedCarbodyshop(
            name ?? string.Empty,
            contactName,
            contactPhone,
            contactEmail,
            street ?? string.Empty,
            houseNumber,
            city ?? string.Empty,
            province,
            postalCode,
            country,
            request.IsActive ?? true,
            notes,
            slotsJson);
    }

    private static void ApplyGeocode(Carbodyshop entity, GeocodeResponse response, DateTime now)
    {
        entity.GeocodingProvider = response.Provider;
        entity.GeocodingAccuracy = response.Accuracy;
        entity.GeocodingError = response.Error is { Length: > 300 }
            ? response.Error[..300]
            : response.Error;
        entity.GeocodedAtUtc = now;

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

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static IResult NotActivated() =>
        Results.Problem(
            title: "Operator not activated",
            detail: "Call POST /api/me/activate first.",
            statusCode: StatusCodes.Status403Forbidden);
}
