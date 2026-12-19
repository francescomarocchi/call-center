using CallCenter.Contracts.Pbx;
using CallCenter.Contracts.Realtime;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Calls.Infrastructure;

/// <summary>
/// Core-side hangup orchestration. Record lookup, status persistence and
/// realtime notifications stay in the core; the PBX edge only executes the
/// 3CX drop command.
/// </summary>
public sealed class CallHangupService(
    PbxCallStore store,
    IncomingCallRegistry registry,
    IPbxEdgeGateway edge,
    IRealtimePublisher realtime,
    ILogger<CallHangupService> logger) : ICallHangupService
{
    public Task<HangupResult> HangupAsync(
        int operatorId,
        string kind,
        string id,
        string? mode,
        CancellationToken ct) =>
        kind.Equals("outbound", StringComparison.OrdinalIgnoreCase)
            ? HangupOutboundAsync(operatorId, id, ct)
            : HangupInboundAsync(operatorId, id, ct);

    private async Task<HangupResult> HangupOutboundAsync(
        int operatorId,
        string rawId,
        CancellationToken ct)
    {
        if (!long.TryParse(rawId, out var recordId))
        {
            return new HangupResult(false, 0, "Identificativo chiamata non valido.");
        }

        var record = await store.FindOutboundCallAsync(recordId, operatorId, ct);
        if (record is null)
        {
            return new HangupResult(false, 0, "Chiamata non trovata.");
        }

        if (record.Status is CallLifecycle.Ended or CallLifecycle.Failed)
        {
            return new HangupResult(true, 0, null);
        }

        var outcome = await edge.DropCallAsync(
            new PbxDropCallCommand(record.Extension, record.Phone, record.ThreeCxCallId),
            ct);
        if (outcome.Dropped == 0 && outcome.FoundCandidates)
        {
            return new HangupResult(false, 0, outcome.Error ?? "3CX ha rifiutato la chiusura della chiamata.");
        }

        var dropped = outcome.Dropped;
        var endedAt = DateTime.UtcNow;
        var alreadyEnded = outcome.Dropped == 0 && !outcome.FoundCandidates;
        var finalStatus = outcome.Dropped > 0 || alreadyEnded
            ? CallLifecycle.Ended
            : CallLifecycle.Failed;
        var durationSeconds = record.AnsweredAtUtc is null
            ? 0
            : (int)Math.Max(0, (endedAt - record.AnsweredAtUtc.Value).TotalSeconds);
        var error = outcome.Dropped > 0
            ? null
            : alreadyEnded ? null : outcome.Error;
        await store.SaveOutboundHangupAsync(
            recordId,
            finalStatus,
            endedAt,
            durationSeconds,
            error,
            ct);

        await realtime.SendToOperatorAsync(
            operatorId,
            new
            {
                type = RealtimeMessageTypes.CallEnded,
                recordId = record.Id,
                callId = record.ThreeCxCallId,
                durationSeconds,
                direction = nameof(CallDirection.Outbound),
                reason = "operator-hangup"
            },
            ct);

        logger.LogInformation(
            "Operator {OperatorId} hung up outbound record {RecordId} (dropped {Dropped}).",
            operatorId,
            recordId,
            dropped);

        return new HangupResult(true, dropped, dropped > 0 ? null : "La chiamata era già terminata.");
    }

    private async Task<HangupResult> HangupInboundAsync(
        int operatorId,
        string rawId,
        CancellationToken ct)
    {
        if (!Guid.TryParse(rawId, out var interactionId))
        {
            return new HangupResult(false, 0, "Identificativo chiamata non valido.");
        }

        var call = (await registry.ForAsync(operatorId, ct))
            .FirstOrDefault(x => x.InteractionId == interactionId);

        if (call is null)
        {
            return new HangupResult(false, 0, "Chiamata non più attiva.");
        }

        var outcome = await edge.DropCallAsync(
            new PbxDropCallCommand(call.Extension, call.Phone, null),
            ct);
        if (outcome.Dropped == 0 && outcome.FoundCandidates)
        {
            return new HangupResult(false, 0, outcome.Error ?? "3CX ha rifiutato la chiusura della chiamata.");
        }

        var dropped = outcome.Dropped;
        await registry.RemoveByInteractionAsync(interactionId, ct);
        await realtime.SendToOperatorAsync(
            operatorId,
            new
            {
                type = RealtimeMessageTypes.CallEnded,
                interactionId,
                caseId = call.CaseId,
                durationSeconds = 0,
                direction = nameof(CallDirection.Inbound),
                reason = "operator-hangup"
            },
            ct);
        await realtime.SendToOperatorAsync(
            operatorId,
            new { type = RealtimeMessageTypes.CallDismissed, interactionId },
            ct);

        logger.LogInformation(
            "Operator {OperatorId} hung up inbound interaction {InteractionId} on {Extension} (dropped {Dropped}).",
            operatorId,
            interactionId,
            call.Extension,
            dropped);

        return new HangupResult(true, dropped, dropped > 0 ? null : "La chiamata era già terminata.");
    }
}
