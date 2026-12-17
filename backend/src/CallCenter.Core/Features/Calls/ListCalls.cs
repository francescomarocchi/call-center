using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Calls;

public static class ListCalls
{
    public static async Task<IResult> Handle(
        CallCenterDbContext db,
        ICurrentUser user,
        CallDirection? direction,
        int? caseId,
        int? take,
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

        var query = db.CallRecords
            .AsNoTracking()
            .Where(x => x.InsuranceId == op.InsuranceId);

        if (direction is not null)
        {
            query = query.Where(x => x.Direction == direction);
        }

        if (caseId is not null)
        {
            query = query.Where(x => x.CaseId == caseId);
        }

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var defaultPageSize = Math.Clamp(
            settings?.ListPageSize ?? AppDefaults.ListPageSize,
            AppLimits.ListPageSizeMinimum,
            AppLimits.ListPageSizeMaximum);
        var maxPageSize = Math.Clamp(
            settings?.ListMaxPageSize ?? AppDefaults.ListMaxPageSize,
            AppLimits.ListPageSizeMinimum,
            AppLimits.ListPageSizeMaximum);
        var limit = Math.Clamp(
            take ?? defaultPageSize,
            AppLimits.ListPageSizeMinimum,
            maxPageSize);
        var items = await query
            .OrderByDescending(x => x.StartedAtUtc)
            .Take(limit)
            .Select(CallRecordProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
