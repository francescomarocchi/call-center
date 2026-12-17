using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

/// <summary>
/// All active callback entries for the operator's company, sorted by due time.
/// Used by the global agenda drawer.
/// </summary>
public static class ListAgenda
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

        var items = await db.Cases
            .AsNoTracking()
            .Where(x =>
                x.InsuranceId == op.InsuranceId &&
                x.Status != CaseStatus.Closed &&
                x.Outcome == null &&
                x.Callbacks.Any(cb =>
                    cb.SupersededAtUtc == null && cb.DeletedAtUtc == null))
            .OrderBy(x => x.Callbacks
                .Where(cb => cb.SupersededAtUtc == null && cb.DeletedAtUtc == null)
                .Min(cb => cb.CallbackAtUtc))
            .Select(CaseProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
