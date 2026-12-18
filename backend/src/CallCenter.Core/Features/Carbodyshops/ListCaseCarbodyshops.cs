using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Carbodyshops.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Carbodyshops;

public static class ListCaseCarbodyshops
{
    public static async Task<IResult> Handle(
        int id,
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
            .SingleOrDefaultAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);
        if (entity is null)
        {
            return Results.NotFound();
        }

        var now = DateTime.UtcNow;
        var warnings = new List<string>();
        var maxDistanceKm = await db.AppSettings
            .AsNoTracking()
            .Where(x => x.Id == CallCenter.Core.Features.Settings.Domain.AppSettings.SingletonId)
            .Select(x => (int?)x.WorkshopMaxDistanceKm)
            .FirstOrDefaultAsync(ct) ?? AppDefaults.WorkshopMaxDistanceKm;

        if (entity.Latitude is null || entity.Longitude is null)
        {
            var geocode = await CaseAddressService.EnsureCaseGeocodedAsync(entity, geocoder, now, ct);
            if (geocode is not null)
            {
                await db.SaveChangesAsync(ct);
            }
        }

        if (entity.Latitude is null || entity.Longitude is null)
        {
            warnings.Add(CaseAddressService.GetGeocodingAddress(entity) is { } addr &&
                         !string.IsNullOrWhiteSpace(addr.Street)
                ? "customer_geocoding_failed"
                : "customer_address_missing");

            return Results.Ok(new CaseCarbodyshopsResponse(
                entity.Id,
                null,
                null,
                CaseAddressService.FormatCustomerAddress(entity),
                entity.GeocodingStatus,
                entity.GeocodingError,
                maxDistanceKm,
                entity.CarbodyshopId,
                entity.AppointmentSlotKey,
                entity.WorkshopSelectionStale,
                [],
                warnings));
        }

        var customerPoint = new GeoPoint(entity.Latitude.Value, entity.Longitude.Value);

        var shops = await db.Carbodyshops
            .AsNoTracking()
            .Include(x => x.Insurances)
            .Where(x =>
                x.IsActive &&
                x.Latitude != null &&
                x.Longitude != null &&
                x.Insurances.Any(link => link.InsuranceId == entity.InsuranceId))
            .ToListAsync(ct);

        var shopIds = shops.Select(x => x.Id).ToList();
        var reservations = shopIds.Count == 0
            ? []
            : await db.CarbodyshopAppointments
                .AsNoTracking()
                .Where(x => shopIds.Contains(x.CarbodyshopId) && x.SlotEndUtc > now)
                .Select(x => new { x.CarbodyshopId, x.SlotStartUtc, x.SlotEndUtc })
                .ToListAsync(ct);

        var eligible = new List<EligibleCarbodyshopDto>();
        var routingFailed = false;

        foreach (var shop in shops)
        {
            if (!CarbodyshopSlots.TryParse(shop.SlotsJson, out var slotsDefinition, out _) ||
                slotsDefinition is null)
            {
                warnings.Add("invalid_carbodyshop_slots");
                continue;
            }

            var route = await CaseAddressService.SafeRouteAsync(
                router,
                customerPoint,
                new GeoPoint(shop.Latitude!.Value, shop.Longitude!.Value),
                ct);
            if (!route.Success)
            {
                routingFailed = true;
                continue;
            }

            if (route.DistanceKm > maxDistanceKm)
            {
                continue;
            }

            var occupied = reservations
                .Where(x => x.CarbodyshopId == shop.Id)
                .Select(x => (x.SlotStartUtc, x.SlotEndUtc));
            var availability = CarbodyshopSlots
                .GetAvailability(slotsDefinition, occupied, now)
                .Select(x => new AppointmentSlotDto(
                    x.Key,
                    x.StartUtc,
                    x.EndUtc,
                    x.Available,
                    x.UnavailableReason))
                .ToList();

            var shopAddress = new CallCenter.Core.Features.Shared.Domain.PostalAddress(
                shop.Street,
                shop.HouseNumber,
                shop.City,
                shop.Province,
                shop.PostalCode,
                shop.Country).Format();

            eligible.Add(new EligibleCarbodyshopDto(
                shop.Id,
                shop.Name,
                shop.ContactName,
                shop.ContactPhone,
                shop.ContactEmail,
                shopAddress,
                shop.Latitude.Value,
                shop.Longitude.Value,
                route.DistanceKm,
                route.DurationMinutes,
                availability.Any(x => x.Available),
                availability,
                shop.Notes));
        }

        if (routingFailed)
        {
            warnings.Add("routing_failed");
        }

        eligible = eligible
            .OrderBy(x => x.DistanceKm)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Results.Ok(new CaseCarbodyshopsResponse(
            entity.Id,
            entity.Latitude,
            entity.Longitude,
            CaseAddressService.FormatCustomerAddress(entity),
            entity.GeocodingStatus,
            entity.GeocodingError,
            maxDistanceKm,
            entity.CarbodyshopId,
            entity.AppointmentSlotKey,
            entity.WorkshopSelectionStale,
            eligible,
            warnings.Distinct().ToList()));
    }
}
