using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

/// <summary>
/// Callbacks shown above the work queue (A1 banners). Callbacks belong to the
/// case, so every operator who can handle it inherits the active entry.
/// </summary>
public static class ListCallbacks
{
    public static async Task<IResult> Handle(
        CallCenterDbContext db,
        ICurrentUser user,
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

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var horizonHours = Math.Clamp(
            settings?.CallbackListHorizonHours ?? AppDefaults.CallbackListHorizonHours,
            AppLimits.CallbackHorizonHoursMinimum,
            AppLimits.CallbackHorizonHoursMaximum);
        var limit = Math.Clamp(
            settings?.CallbackListLimit ?? AppDefaults.CallbackListLimit,
            AppLimits.CallbackListLimitMinimum,
            AppLimits.CallbackListLimitMaximum);

        var horizon = DateTime.UtcNow.AddHours(horizonHours);
        var items = await db.Cases
            .AsNoTracking()
            .Where(x =>
                x.InsuranceId == op.InsuranceId &&
                x.Status != CaseStatus.Closed &&
                x.Outcome == null &&
                x.Callbacks.Any(cb =>
                    cb.SupersededAtUtc == null &&
                    cb.DeletedAtUtc == null &&
                    cb.CallbackAtUtc <= horizon))
            .OrderBy(x => x.Callbacks
                .Where(cb =>
                    cb.SupersededAtUtc == null &&
                    cb.DeletedAtUtc == null &&
                    cb.CallbackAtUtc <= horizon)
                .Min(cb => cb.CallbackAtUtc))
            .Take(limit)
            .Select(CaseProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
