using CallCenter.Contracts.Messaging;
using CallCenter.Contracts.Realtime;
using CallCenter.Core.Features.Calls.Infrastructure;
using CallCenter.Core.Features.Settings.Infrastructure;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>
/// Core-side consumer of PBX edge events. This is the only place where edge
/// events turn into ledger updates, shared state changes and operator realtime
/// pushes; the edge itself never calls core services.
/// </summary>
public sealed class CorePbxEventProcessor(
    IncomingCallRouter router,
    CoreTelephonyStatusStore telephonyStatus,
    PbxCallStore store,
    IncomingCallRegistry registry,
    OperatorWorkState workState,
    RuntimeSettings runtime,
    IRealtimePublisher realtime,
    ILogger<CorePbxEventProcessor> logger
) : IPbxEventProcessor
{
    public async Task HandleAsync(PbxEventEnvelope envelope, CancellationToken ct = default)
    {
        try
        {
            switch (envelope.Type)
            {
                case PbxEventTypes.TelephonyStatus:
                    await HandleTelephonyStatusAsync(Read<PbxTelephonyStatusPayload>(envelope), ct);
                    break;

                case PbxEventTypes.ParticipantUpserted:
                {
                    var payload = Read<PbxParticipantEventPayload>(envelope);
                    await router.OnParticipantUpsertedAsync(payload.Dn, payload.ParticipantId, ct);
                    break;
                }

                case PbxEventTypes.ParticipantRemoved:
                {
                    var payload = Read<PbxParticipantEventPayload>(envelope);
                    await router.OnParticipantRemovedAsync(payload.Dn, payload.ParticipantId, ct);
                    break;
                }

                case PbxEventTypes.CallStateChanged:
                    await HandleCallStateAsync(Read<PbxCallStatePayload>(envelope), ct);
                    break;

                case PbxEventTypes.CallEnded:
                    await HandleCallEndedAsync(Read<PbxCallEndedPayload>(envelope), ct);
                    break;

                case PbxEventTypes.OutboundStarted:
                    await HandleOutboundStartedAsync(Read<PbxOutboundStartedPayload>(envelope), ct);
                    break;

                default:
                    logger.LogDebug("Ignoring unknown PBX event type {EventType}.", envelope.Type);
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Could not process PBX event {EventType} ({EventId}).",
                envelope.Type,
                envelope.EventId
            );
        }
    }

    private async Task HandleTelephonyStatusAsync(
        PbxTelephonyStatusPayload payload,
        CancellationToken ct
    )
    {
        telephonyStatus.Update(payload);
        await realtime.BroadcastAsync(
            new
            {
                type = RealtimeMessageTypes.TelephonyStatus,
                status = new
                {
                    enabled = payload.Enabled,
                    connected = payload.Connected,
                    appDn = payload.AppDn,
                    extension = payload.Extension,
                    lastError = payload.LastError,
                    updatedAtUtc = payload.UpdatedAtUtc,
                },
            },
            ct
        );
    }

    private async Task HandleCallStateAsync(PbxCallStatePayload payload, CancellationToken ct)
    {
        var status = Enum.TryParse<CallLifecycle>(payload.Status, ignoreCase: true, out var parsed)
            ? parsed
            : CallLifecycle.Dialing;
        await store.UpdateCallRecordAsync(
            payload.RecordId,
            new CallRecordUpdate(status, payload.AnsweredAtUtc, null, null, payload.CallId, null),
            ct
        );

        if (payload.Direction == CallDirection.Inbound)
        {
            await realtime.SendToOperatorAsync(
                payload.OperatorId,
                new
                {
                    type = RealtimeMessageTypes.CallState,
                    interactionId = payload.InteractionId,
                    recordId = payload.RecordId,
                    status = payload.Status,
                    rawStatus = payload.RawStatus,
                    answeredAtUtc = payload.AnsweredAtUtc,
                },
                ct
            );
        }
        else
        {
            await realtime.SendToOperatorAsync(
                payload.OperatorId,
                new
                {
                    type = RealtimeMessageTypes.CallState,
                    recordId = payload.RecordId,
                    callId = payload.CallId,
                    status = payload.Status,
                    rawStatus = payload.RawStatus,
                    answeredAtUtc = payload.AnsweredAtUtc,
                },
                ct
            );
        }
    }

    private async Task HandleCallEndedAsync(PbxCallEndedPayload payload, CancellationToken ct)
    {
        await store.UpdateCallRecordAsync(
            payload.RecordId,
            new CallRecordUpdate(
                payload.Failed ? CallLifecycle.Failed : CallLifecycle.Ended,
                payload.AnsweredAtUtc,
                payload.EndedAtUtc,
                payload.DurationSeconds,
                payload.CallId,
                payload.Error
            ),
            CancellationToken.None
        );

        if (payload.Direction == CallDirection.Inbound)
        {
            if (payload.InteractionId is Guid interactionId)
            {
                await registry.RemoveByInteractionAsync(interactionId, CancellationToken.None);
            }

            if (payload.ParticipantId is int participantId)
            {
                await registry.RemoveByParticipantAsync(participantId, CancellationToken.None);
            }

            await realtime.SendToOperatorAsync(
                payload.OperatorId,
                new
                {
                    type = RealtimeMessageTypes.CallEnded,
                    interactionId = payload.InteractionId,
                    recordId = payload.RecordId,
                    caseId = payload.CaseId,
                    durationSeconds = payload.DurationSeconds,
                    direction = nameof(CallDirection.Inbound),
                    atUtc = payload.EndedAtUtc,
                },
                CancellationToken.None
            );

            if (payload.InteractionId is not null)
            {
                await realtime.SendToOperatorAsync(
                    payload.OperatorId,
                    new
                    {
                        type = RealtimeMessageTypes.CallDismissed,
                        interactionId = payload.InteractionId,
                    },
                    CancellationToken.None
                );
            }

            if (!payload.Failed && payload.CaseId is not null)
            {
                await BeginWrapUpAsync(payload.OperatorId);
            }
        }
        else
        {
            await realtime.SendToOperatorAsync(
                payload.OperatorId,
                new
                {
                    type = RealtimeMessageTypes.CallEnded,
                    recordId = payload.RecordId,
                    callId = payload.CallId,
                    durationSeconds = payload.DurationSeconds,
                    direction = nameof(CallDirection.Outbound),
                },
                CancellationToken.None
            );

            if (!payload.Failed)
            {
                await BeginWrapUpAsync(payload.OperatorId);
            }
        }
    }

    private async Task HandleOutboundStartedAsync(
        PbxOutboundStartedPayload payload,
        CancellationToken ct
    )
    {
        await realtime.SendToOperatorAsync(
            payload.OperatorId,
            new
            {
                type = RealtimeMessageTypes.OutboundCall,
                call = new
                {
                    recordId = payload.RecordId,
                    caseId = payload.CaseId,
                    externalRef = payload.ExternalRef,
                    firstName = payload.FirstName,
                    lastName = payload.LastName,
                    phone = payload.Phone,
                    extension = payload.Extension,
                    status = CallLifecycle.Dialing.ToString(),
                    startedAtUtc = payload.StartedAtUtc,
                },
            },
            ct
        );
    }

    private async Task BeginWrapUpAsync(int operatorId)
    {
        var wrapUpSeconds = await runtime.GetWrapUpSecondsAsync(CancellationToken.None);
        await workState.BeginWrapUpAsync(
            operatorId,
            TimeSpan.FromSeconds(wrapUpSeconds),
            CancellationToken.None
        );
    }

    private static T Read<T>(PbxEventEnvelope envelope)
    {
        var payload = PbxMessageSerializer.FromPayload<T>(envelope.Payload);
        return payload is not null
            ? payload
            : throw new InvalidOperationException(
                $"Missing payload for PBX event '{envelope.Type}'."
            );
    }
}
