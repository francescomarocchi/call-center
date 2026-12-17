using CallCenter.Contracts.Realtime;

namespace CallCenter.PbxEdge;

/// <summary>
/// Local in-process implementation of the PBX edge event port: feeds Call
/// Control participant events into the Core router and publishes telephony
/// status changes through the realtime publisher. A remote edge deployment
/// will replace this with an event/command adapter.
/// </summary>
public sealed class LocalPbxEventSink(
    IncomingCallRouter router,
    IRealtimePublisher realtime) : IPbxEventSink
{
    public ValueTask OnParticipantEventAsync(
        ParticipantEvent participantEvent,
        CancellationToken ct) =>
        participantEvent.Upserted
            ? new ValueTask(router.OnParticipantUpsertedAsync(
                participantEvent.Dn,
                participantEvent.ParticipantId,
                ct))
            : new ValueTask(router.OnParticipantRemovedAsync(
                participantEvent.Dn,
                participantEvent.ParticipantId,
                ct));

    public Task OnTelephonyStatusAsync(
        TelephonyStatusSnapshot status,
        bool configured,
        CancellationToken ct) =>
        realtime.BroadcastAsync(
            new
            {
                type = RealtimeMessageTypes.TelephonyStatus,
                status = new
                {
                    enabled = configured,
                    connected = status.Connected,
                    appDn = status.AppDn,
                    extension = status.Extension,
                    lastError = status.LastError,
                    updatedAtUtc = status.UpdatedAtUtc
                }
            },
            ct);
}
