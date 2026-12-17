using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.Realtime;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Auth;

public sealed record DismissCallWaitingResponse(string Id, bool Closed);

public static class DismissCallWaiting
{
    public static async Task<IResult> Handle(
        string id,
        CallCenterDbContext db,
        ICurrentUser user,
        OperatorRealtimeCommands commands,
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

        var closed = await commands.DismissCallWaitingAsync(op.Id, id, ct);
        return Results.Ok(new DismissCallWaitingResponse(id, closed));
    }
}
