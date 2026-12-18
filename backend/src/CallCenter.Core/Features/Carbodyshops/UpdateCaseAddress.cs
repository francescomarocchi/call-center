using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Carbodyshops.Infrastructure;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Carbodyshops;

public sealed record UpdateCaseAddressRequest(
    string? Street,
    string? HouseNumber,
    string? City,
    string? Province,
    string? PostalCode,
    string? Country);

public static class UpdateCaseAddress
{
    public static async Task<IResult> Handle(
        int id,
        UpdateCaseAddressRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        IGeocodingProvider geocoder,
        IRoutingProvider router,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var entity = await db.Cases
            .Include(x => x.LockedByOperator)
            .SingleOrDefaultAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);
        if (entity is null)
        {
            return Results.NotFound();
        }

        if (entity.Status == CaseStatus.Closed || entity.Outcome is not null)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "A closed case cannot be modified.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (entity.LockedByOperatorId is not null && entity.LockedByOperatorId != op.Id)
        {
            return Results.Problem(
                title: "Case is locked",
                detail: $"{entity.LockedByOperator?.DisplayName ?? "Another operator"} is working on this case.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var errors = new Dictionary<string, string[]>();
        var street = request.Street?.Trim();
        var city = request.City?.Trim();
        var houseNumber = Clean(request.HouseNumber);
        var province = Clean(request.Province);
        var postalCode = Clean(request.PostalCode);
        var country = Clean(request.Country) ?? "Italia";

        if (string.IsNullOrWhiteSpace(street) || street.Length > 256)
        {
            errors["street"] = ["Street is required and cannot exceed 256 characters."];
        }
        if (string.IsNullOrWhiteSpace(city) || city.Length > 128)
        {
            errors["city"] = ["City is required and cannot exceed 128 characters."];
        }
        if (houseNumber is { Length: > 32 })
        {
            errors["houseNumber"] = ["House number cannot exceed 32 characters."];
        }
        if (province is { Length: > 64 })
        {
            errors["province"] = ["Province cannot exceed 64 characters."];
        }
        if (postalCode is { Length: > 16 })
        {
            errors["postalCode"] = ["Postal code cannot exceed 16 characters."];
        }
        if (country.Length > 64)
        {
            errors["country"] = ["Country cannot exceed 64 characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var now = DateTime.UtcNow;
        var address = CaseAddressService.ApplyStructuredAddress(
            entity,
            new PostalAddress(street!, houseNumber, city!, province, postalCode, country));

        var geocode = await CaseAddressService.GeocodeAndApplyAsync(entity, address, geocoder, now, ct);

        var maxDistanceKm = await db.AppSettings
            .AsNoTracking()
            .Where(x => x.Id == CallCenter.Core.Features.Settings.Domain.AppSettings.SingletonId)
            .Select(x => (int?)x.WorkshopMaxDistanceKm)
            .FirstOrDefaultAsync(ct) ?? AppDefaults.WorkshopMaxDistanceKm;

        if (entity.CarbodyshopId is not null)
        {
            await RefreshSelectedWorkshopAsync(
                db,
                entity,
                maxDistanceKm,
                geocode,
                router,
                now,
                ct);
        }

        entity.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == entity.Id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);
        return Results.Ok(dto);
    }

    private static async Task RefreshSelectedWorkshopAsync(
        CallCenterDbContext db,
        CaseFile entity,
        int maxDistanceKm,
        GeocodeResponse geocode,
        IRoutingProvider router,
        DateTime now,
        CancellationToken ct)
    {
        if (!geocode.Success || entity.Latitude is null || entity.Longitude is null)
        {
            entity.WorkshopSelectionStale = true;
            return;
        }

        var shop = await db.Carbodyshops
            .AsNoTracking()
            .Include(x => x.Insurances)
            .SingleOrDefaultAsync(x => x.Id == entity.CarbodyshopId, ct);

        if (shop is null || !shop.IsActive ||
            shop.Latitude is null || shop.Longitude is null ||
            shop.Insurances.All(x => x.InsuranceId != entity.InsuranceId))
        {
            entity.WorkshopSelectionStale = true;
            return;
        }

        var route = await CaseAddressService.SafeRouteAsync(
            router,
            new GeoPoint(entity.Latitude.Value, entity.Longitude.Value),
            new GeoPoint(shop.Latitude.Value, shop.Longitude.Value),
            ct);

        if (!route.Success)
        {
            entity.WorkshopSelectionStale = true;
            return;
        }

        entity.WorkshopDistanceKm = route.DistanceKm;
        entity.WorkshopDurationMinutes = route.DurationMinutes;
        entity.WorkshopName = shop.Name;
        entity.WorkshopAddress = new PostalAddress(
            shop.Street,
            shop.HouseNumber,
            shop.City,
            shop.Province,
            shop.PostalCode,
            shop.Country).Format();
        entity.WorkshopSelectionStale = route.DistanceKm > maxDistanceKm;
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }
}
