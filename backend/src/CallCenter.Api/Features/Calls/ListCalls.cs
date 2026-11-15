using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Calls;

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

        var limit = Math.Clamp(take ?? 100, 1, 500);
        var items = await query
            .OrderByDescending(x => x.StartedAtUtc)
            .Take(limit)
            .Select(CallRecordProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
