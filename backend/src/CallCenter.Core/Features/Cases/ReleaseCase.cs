using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

/// <summary>
/// Releases the single-worker lock ("Torna alla coda" in the wireframe).
/// Idempotent: releasing a case that is not locked is a no-op.
/// </summary>
public static class ReleaseCase
{
    public static async Task<IResult> Handle(
        int id,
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

        var entity = await db.Cases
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

        if (entity.LockedByOperatorId == op.Id)
        {
            var hasLiveCall = await db.CallRecords.AnyAsync(
                x =>
                    x.CaseId == id &&
                    (x.Status == CallLifecycle.Dialing ||
                     x.Status == CallLifecycle.Ringing ||
                     x.Status == CallLifecycle.Active ||
                     x.Status == CallLifecycle.Held),
                ct);

            if (hasLiveCall)
            {
                return Results.Problem(
                    title: "Call in progress",
                    detail: "A case cannot be released while a call is in progress.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            entity.LockedByOperatorId = null;
            entity.LockedAtUtc = null;
            entity.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == entity.Id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

        return Results.Ok(dto);
    }
}
