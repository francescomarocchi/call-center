using CallCenter.Contracts.Realtime;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Shared.Infrastructure.Realtime;

/// <summary>
/// Operator commands that dismiss transient state (live call banner, busy-owner
/// notice). Used by both the REST command endpoints and the legacy WebSocket
/// compatibility command handler.
/// </summary>
public sealed class OperatorRealtimeCommands(
    IncomingCallRegistry registry,
    CallWaitingRegistry callWaiting,
    IRealtimePublisher realtime)
{
    public async Task<bool> DismissCallWaitingAsync(
        int operatorId,
        string id,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id)
            || !await callWaiting.RemoveAsync(id, operatorId, ct))
        {
            return false;
        }

        await realtime.SendToOperatorAsync(
            operatorId,
            new { type = RealtimeMessageTypes.CallWaitingClosed, id },
            ct);
        return true;
    }

    public async Task<bool> DismissCallAsync(
        int operatorId,
        Guid? interactionId,
        int? participantId,
        CancellationToken ct)
    {
        if (interactionId is null && participantId is null)
        {
            return false;
        }

        if (interactionId is Guid interaction)
        {
            await registry.RemoveByInteractionAsync(interaction, ct);
        }
        else if (participantId is int participant)
        {
            await registry.RemoveByParticipantAsync(participant, ct);
        }

        await realtime.SendToOperatorAsync(
            operatorId,
            new
            {
                type = RealtimeMessageTypes.CallDismissed,
                interactionId,
                participantId
            },
            ct);
        return true;
    }
}
