using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.Realtime;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Auth;

public sealed record PauseRequest(bool Paused);

public sealed record PauseResponse(MeResponse Me, bool QueueStatusUpdated);

/// <summary>
/// Operator pause: stops backend routing immediately and asks 3CX to log the
/// extension out of its queues. The current call, if any, is untouched.
/// </summary>
public static class PauseMe
{
    public static async Task<IResult> Handle(
        PauseRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        IQueueStatusService queueStatus,
        IRealtimePublisher realtime,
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
        if (op.IsPaused != request.Paused)
        {
            op.IsPaused = request.Paused;
            op.PausedAtUtc = request.Paused ? now : null;
            op.UpdatedAtUtc = now;
            await db.SaveChangesAsync(ct);
        }

        var extension = await db.OperatorExtensions
            .Where(x => x.OperatorId == op.Id && x.ValidToUtc == null)
            .OrderByDescending(x => x.ValidFromUtc)
            .Select(x => x.Extension)
            .FirstOrDefaultAsync(ct);

        // Apply even when the flag did not change: this also resynchronises a
        // 3CX queue status that was changed outside the app.
        var queueStatusUpdated = await queueStatus.SetQueueStatusAsync(
            extension ?? string.Empty,
            loggedIn: !request.Paused,
            CancellationToken.None);

        var me = await MeResponse.CreateAsync(db, op, ct);
        await realtime.SendToOperatorAsync(
            op.Id,
            new { type = "me", me },
            CancellationToken.None);

        return Results.Ok(new PauseResponse(me, queueStatusUpdated));
    }
}
