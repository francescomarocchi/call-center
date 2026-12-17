using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

/// <summary>
/// Implements A1 "Prossimo incarico": the backend picks the most urgent
/// assignable case, locks it to the operator and returns it.
/// </summary>
public static class NextCase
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

        var now = DateTime.UtcNow;
        var entity = await db.Cases
            .Where(x =>
                x.InsuranceId == op.InsuranceId &&
                x.Status != CaseStatus.Closed &&
                x.Outcome == null &&
                (x.State == CaseState.NewContact || x.State == CaseState.ToCallBack) &&
                (x.LockedByOperatorId == null || x.LockedByOperatorId == op.Id))
            .OrderByDescending(x =>
                x.Callbacks.Any(cb =>
                    cb.SupersededAtUtc == null &&
                    cb.DeletedAtUtc == null &&
                    cb.CallbackAtUtc <= now))
            .ThenByDescending(x =>
                x.Priority == CasePriority.High ? AppLimits.CasePriorityHighRank :
                x.Priority == CasePriority.Normal ? AppLimits.CasePriorityNormalRank :
                AppLimits.CasePriorityLowRank)
            .ThenBy(x => x.DueAtUtc == null)
            .ThenBy(x => x.DueAtUtc)
            .ThenBy(x => x.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (entity is null)
        {
            return Results.Problem(
                title: "No assignable cases",
                detail: "The queue is empty for this operator.",
                statusCode: StatusCodes.Status404NotFound);
        }

        entity.LockedByOperatorId = op.Id;
        entity.LockedAtUtc = now;
        entity.AssignedOperatorId ??= op.Id;
        entity.Status = CaseStatus.InProgress;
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
