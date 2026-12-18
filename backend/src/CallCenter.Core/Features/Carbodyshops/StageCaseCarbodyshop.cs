using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Carbodyshops.Infrastructure;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Carbodyshops;

public sealed record StageCarbodyshopRequest(int? CarbodyshopId, string? SlotKey);

/// <summary>
/// Stages the operator's workshop + slot choice while the call is in progress.
/// No reservation is created here: the authoritative exclusivity check happens
/// transactionally when the case is closed in wrap-up.
/// </summary>
public static class StageCaseCarbodyshop
{
    public static async Task<IResult> Stage(
        int id,
        StageCarbodyshopRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        IGeocodingProvider geocoder,
        IRoutingProvider router,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return NotActivated();
        }

        var entity = await db.Cases
            .Include(x => x.LockedByOperator)
            .SingleOrDefaultAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);
        if (entity is null)
        {
            return Results.NotFound();
        }

        var guard = GuardMutable(entity, op.Id);
        if (guard is not null)
        {
            return guard;
        }

        var errors = new Dictionary<string, string[]>();
        if (request.CarbodyshopId is null or <= 0)
        {
            errors["carbodyshopId"] = ["Choose a carbodyshop."];
        }
        var slotKey = request.SlotKey?.Trim();
        if (string.IsNullOrWhiteSpace(slotKey) || slotKey.Length > 64)
        {
            errors["slotKey"] = ["Choose an appointment slot."];
        }
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var shop = await db.Carbodyshops
            .Include(x => x.Insurances)
            .SingleOrDefaultAsync(x => x.Id == request.CarbodyshopId!.Value, ct);
        if (shop is null || !shop.IsActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["carbodyshopId"] = ["The selected carbodyshop does not exist or is inactive."],
            });
        }

        if (shop.Insurances.All(x => x.InsuranceId != entity.InsuranceId))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["carbodyshopId"] = ["The selected carbodyshop does not work with this insurance company."],
            });
        }

        if (!CarbodyshopSlots.TryParse(shop.SlotsJson, out var slotsDefinition, out _) ||
            slotsDefinition is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["carbodyshopId"] = ["The selected carbodyshop has no valid appointment slots."],
            });
        }

        var slot = slotsDefinition.Slots.FirstOrDefault(x => x.Key == slotKey);
        if (slot is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["slotKey"] = ["The selected appointment slot does not exist."],
            });
        }

        var now = DateTime.UtcNow;
        if (slot.StartUtc <= now)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["slotKey"] = ["The selected appointment slot is in the past."],
            });
        }

        var alreadyBooked = await db.CarbodyshopAppointments.AnyAsync(
            x =>
                x.CarbodyshopId == shop.Id &&
                x.SlotStartUtc < slot.EndUtc &&
                x.SlotEndUtc > slot.StartUtc,
            ct);
        if (alreadyBooked)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["slotKey"] = ["The selected appointment slot is already occupied."],
            });
        }

        if (entity.Latitude is null || entity.Longitude is null)
        {
            var geocode = await CaseAddressService.EnsureCaseGeocodedAsync(entity, geocoder, now, ct);
            if (geocode is not null)
            {
                await db.SaveChangesAsync(ct);
            }
        }

        if (entity.Latitude is null || entity.Longitude is null || shop.Latitude is null || shop.Longitude is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["address"] = ["Both the customer address and the carbodyshop address must be geocoded."],
            });
        }

        var maxDistanceKm = await db.AppSettings
            .AsNoTracking()
            .Where(x => x.Id == CallCenter.Core.Features.Settings.Domain.AppSettings.SingletonId)
            .Select(x => (int?)x.WorkshopMaxDistanceKm)
            .FirstOrDefaultAsync(ct) ?? AppDefaults.WorkshopMaxDistanceKm;

        var route = await CaseAddressService.SafeRouteAsync(
            router,
            new GeoPoint(entity.Latitude.Value, entity.Longitude.Value),
            new GeoPoint(shop.Latitude.Value, shop.Longitude.Value),
            ct);
        if (!route.Success)
        {
            return Results.Problem(
                title: "Routing unavailable",
                detail: route.Error ?? "Unable to calculate the driving distance.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (route.DistanceKm > maxDistanceKm)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["carbodyshopId"] =
                [
                    $"The selected carbodyshop is {route.DistanceKm:0.0} km away, above the {maxDistanceKm} km limit."
                ],
            });
        }

        var shopAddress = new PostalAddress(
            shop.Street,
            shop.HouseNumber,
            shop.City,
            shop.Province,
            shop.PostalCode,
            shop.Country).Format();

        entity.CarbodyshopId = shop.Id;
        entity.WorkshopName = shop.Name;
        entity.WorkshopAddress = shopAddress;
        entity.WorkshopDistanceKm = route.DistanceKm;
        entity.WorkshopDurationMinutes = route.DurationMinutes;
        entity.AppointmentSlotKey = slot.Key;
        entity.AppointmentStartUtc = slot.StartUtc;
        entity.AppointmentEndUtc = slot.EndUtc;
        entity.AppointmentAtUtc = slot.StartUtc;
        entity.WorkshopSelectionStale = false;
        entity.UpdatedAtUtc = now;

        await db.SaveChangesAsync(ct);
        return Results.Ok(await ProjectAsync(db, entity.Id, ct));
    }

    public static async Task<IResult> Clear(
        int id,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return NotActivated();
        }

        var entity = await db.Cases
            .Include(x => x.LockedByOperator)
            .SingleOrDefaultAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);
        if (entity is null)
        {
            return Results.NotFound();
        }

        var guard = GuardMutable(entity, op.Id);
        if (guard is not null)
        {
            return guard;
        }

        entity.CarbodyshopId = null;
        entity.WorkshopName = null;
        entity.WorkshopAddress = null;
        entity.WorkshopDistanceKm = null;
        entity.WorkshopDurationMinutes = null;
        entity.AppointmentSlotKey = null;
        entity.AppointmentStartUtc = null;
        entity.AppointmentEndUtc = null;
        entity.AppointmentAtUtc = null;
        entity.WorkshopSelectionStale = false;
        entity.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return Results.Ok(await ProjectAsync(db, entity.Id, ct));
    }

    private static IResult? GuardMutable(CaseFile entity, int operatorId)
    {
        if (entity.Status == CaseStatus.Closed || entity.Outcome is not null)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "A closed case cannot be modified.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (entity.LockedByOperatorId is not null && entity.LockedByOperatorId != operatorId)
        {
            return Results.Problem(
                title: "Case is locked",
                detail: $"{entity.LockedByOperator?.DisplayName ?? "Another operator"} is working on this case.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return null;
    }

    private static Task<CaseDto> ProjectAsync(CallCenterDbContext db, int id, CancellationToken ct) =>
        db.Cases
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

    private static IResult NotActivated() =>
        Results.Problem(
            title: "Operator not activated",
            detail: "Call POST /api/me/activate first.",
            statusCode: StatusCodes.Status403Forbidden);
}
