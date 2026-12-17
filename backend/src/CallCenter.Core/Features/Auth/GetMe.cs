using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;

namespace CallCenter.Core.Features.Auth;

public static class GetMe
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
                detail: "Call POST /api/me/activate with an insurance code and the current extension.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return Results.Ok(await MeResponse.CreateAsync(db, op, ct));
    }
}
