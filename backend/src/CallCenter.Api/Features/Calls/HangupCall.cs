using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Calls.Infrastructure;

namespace CallCenter.Api.Features.Calls;

public sealed record HangupCallRequest(string? Kind, string? Id, string? Mode);

public static class HangupCall
{
    public static async Task<IResult> Handle(
        HangupCallRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        ActiveCallHangupService hangup,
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

        if (string.IsNullOrWhiteSpace(request.Kind) || string.IsNullOrWhiteSpace(request.Id))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["request"] = ["kind and id are required."]
            });
        }

        var result = await hangup.HangupAsync(
            op.Id,
            request.Kind,
            request.Id,
            request.Mode,
            ct);

        return result.Ok
            ? Results.Ok(new { ok = true, dropped = result.Dropped, warning = result.Error })
            : Results.Problem(
                title: "Hangup failed",
                detail: result.Error,
                statusCode: StatusCodes.Status409Conflict);
    }
}
