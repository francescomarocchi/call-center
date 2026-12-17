using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public static class GetCase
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

        var item = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == id && x.InsuranceId == op.InsuranceId)
            .Select(CaseProjection.Value)
            .SingleOrDefaultAsync(ct);

        return item is null
            ? Results.NotFound()
            : Results.Ok(item);
    }
}
