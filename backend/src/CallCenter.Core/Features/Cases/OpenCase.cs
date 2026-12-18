using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

/// <summary>
/// Locks a case to the current operator (A2 preview). Another operator holding
/// the lock gets a 409; the UI shows the case read-only in that situation.
/// </summary>
public static class OpenCase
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

        var now = DateTime.UtcNow;
        entity.LockedByOperatorId = op.Id;
        entity.LockedAtUtc = entity.LockedAtUtc ?? now;
        entity.AssignedOperatorId ??= op.Id;
        if (entity.Status is CaseStatus.New or CaseStatus.Assigned)
        {
            entity.Status = CaseStatus.InProgress;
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
}
