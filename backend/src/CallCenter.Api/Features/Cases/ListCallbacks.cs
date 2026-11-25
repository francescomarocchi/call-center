using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Cases;

/// <summary>
/// Callbacks shown above the work queue (A1 banners). An agreed callback is
/// visible to everyone; a personal "mio ricontatto" only to its operator.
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

        var horizon = DateTime.UtcNow.AddHours(24);
        var items = await db.Cases
            .AsNoTracking()
            .Where(x =>
                x.InsuranceId == op.InsuranceId &&
                x.Status != CaseStatus.Closed &&
                x.Outcome == null &&
                x.CallbackAtUtc != null &&
                x.CallbackAtUtc <= horizon &&
                (x.CallbackKind == CallbackKind.Agreed ||
                 (x.CallbackKind == CallbackKind.Mine && x.AssignedOperatorId == op.Id)))
            .OrderBy(x => x.CallbackAtUtc)
            .Take(5)
            .Select(CaseProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
