using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Cases;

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

        if (entity.LockedByOperatorId == op.Id)
        {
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
