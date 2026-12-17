using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public sealed record AssignCaseRequest(int? OperatorId);

public static class AssignCase
{
    public static async Task<IResult> Handle(
        int id,
        AssignCaseRequest request,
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

        if (entity.Status == CaseStatus.Closed)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "Reopen the case before assigning it.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (request.OperatorId is null)
        {
            entity.AssignedOperatorId = null;
            entity.Status = CaseStatus.New;
        }
        else
        {
            var target = await db.Operators
                .SingleOrDefaultAsync(x => x.Id == request.OperatorId.Value && x.IsActive, ct);

            if (target is null || target.InsuranceId != op.InsuranceId)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["operatorId"] = ["Operator not found or not eligible for this insurance."]
                });
            }

            entity.AssignedOperatorId = target.Id;
            entity.Status = CaseStatus.Assigned;
        }

        entity.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == entity.Id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

        return Results.Ok(dto);
    }
}
