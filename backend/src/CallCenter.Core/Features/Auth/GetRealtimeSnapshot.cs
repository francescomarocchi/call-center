using CallCenter.Realtime;

namespace CallCenter.Core.Features.Auth;

public sealed record RealtimeSnapshotResponse(IReadOnlyList<object> Messages);

/// <summary>
/// REST snapshot of the messages the local WebSocket sends on connect (hello,
/// telephony status, pending calls/prompts, active outbound call). A managed
/// notification transport can seed/resync state from this endpoint without
/// relying on socket replay.
/// </summary>
public static class GetRealtimeSnapshot
{
    public static async Task<IResult> Handle(
        HttpContext context,
        IRealtimeSessionSource sessionSource,
        CancellationToken ct)
    {
        var session = await sessionSource.ResolveAsync(context, ct);
        if (session is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        return Results.Ok(new RealtimeSnapshotResponse(session.InitialMessages));
    }
}
