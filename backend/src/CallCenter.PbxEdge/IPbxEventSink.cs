namespace CallCenter.PbxEdge;

/// <summary>
/// Outbound port of the PBX edge: raw PBX Call Control events and telephony
/// status changes are handed to the host process, which in the target
/// deployment publishes them to the cloud core instead of handling them
/// locally.
/// </summary>
public interface IPbxEventSink
{
    ValueTask OnParticipantEventAsync(ParticipantEvent participantEvent, CancellationToken ct);

    Task OnTelephonyStatusAsync(
        TelephonyStatusSnapshot status,
        bool configured,
        CancellationToken ct);
}
