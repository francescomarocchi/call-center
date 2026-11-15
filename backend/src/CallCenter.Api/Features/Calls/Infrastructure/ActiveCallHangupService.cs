using System.Text.Json;
using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using CallCenter.Api.Features.Telephony.Infrastructure;
using CallCenter.Api.Features.Calls.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Calls.Infrastructure;

public sealed record HangupResult(bool Ok, int Dropped, string? Error);

/// <summary>
/// Drops the participant(s) of the operator's active call on 3CX.
/// "Reject" and "Hang up" use the same primitive: the difference is the phase
/// of the call when the operator presses the button.
/// </summary>
public sealed class ActiveCallHangupService(
    IServiceScopeFactory scopes,
    ITelephonyGateway gateway,
    ActiveCallsService activeCalls,
    IncomingCallRegistry registry,
    RealtimeConnections realtime,
    ILogger<ActiveCallHangupService> logger)
{
    public async Task<HangupResult> HangupAsync(
        int operatorId,
        string kind,
        string id,
        string? mode,
        CancellationToken ct)
    {
        return kind.Equals("outbound", StringComparison.OrdinalIgnoreCase)
            ? await HangupOutboundAsync(operatorId, id, ct)
            : await HangupInboundAsync(operatorId, id, ct);
    }

    private async Task<HangupResult> HangupOutboundAsync(
        int operatorId,
        string rawId,
        CancellationToken ct)
    {
        if (!long.TryParse(rawId, out var recordId))
        {
            return new HangupResult(false, 0, "Identificativo chiamata non valido.");
        }

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var record = await db.CallRecords
            .SingleOrDefaultAsync(x => x.Id == recordId && x.OperatorId == operatorId, ct);

        if (record is null)
        {
            return new HangupResult(false, 0, "Chiamata non trovata.");
        }

        if (record.Status is CallLifecycle.Ended or CallLifecycle.Failed)
        {
            return new HangupResult(true, 0, null);
        }

        // The outbound tracker stores the XAPI ActiveCall id; dropping by id
        // is the most reliable path for user extensions.
        var droppedById = false;
        if (record.ThreeCxCallId is long activeCallId
            && activeCallId is > 0 and <= int.MaxValue)
        {
            droppedById = await activeCalls.DropCallAsync((int)activeCallId, ct);
        }

        var outcome = droppedById
            ? new DropOutcome(1, true, null)
            : await DropOnExtensionAsync(
                record.Extension,
                record.Phone,
                record.ThreeCxCallId,
                ct);

        if (outcome.Dropped == 0 && outcome.FoundCandidates)
        {
            return new HangupResult(false, 0, outcome.Error ?? "3CX ha rifiutato la chiusura della chiamata.");
        }

        var dropped = outcome.Dropped;
        var endedAt = DateTime.UtcNow;
        var alreadyEnded = outcome.Dropped == 0 && !outcome.FoundCandidates;
        record.Status = outcome.Dropped > 0 || alreadyEnded
            ? CallLifecycle.Ended
            : CallLifecycle.Failed;
        record.EndedAtUtc = endedAt;
        record.DurationSeconds = record.AnsweredAtUtc is null
            ? 0
            : (int)Math.Max(0, (endedAt - record.AnsweredAtUtc.Value).TotalSeconds);
        record.Error = outcome.Dropped > 0
            ? null
            : alreadyEnded ? null : outcome.Error;
        record.UpdatedAtUtc = endedAt;
        await db.SaveChangesAsync(ct);

        await realtime.SendToOperatorAsync(
            operatorId,
            new
            {
                type = "call-ended",
                recordId = record.Id,
                callId = record.ThreeCxCallId,
                durationSeconds = record.DurationSeconds,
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

        var call = registry.For(operatorId)
            .FirstOrDefault(x => x.InteractionId == interactionId);

        if (call is null)
        {
            return new HangupResult(false, 0, "Chiamata non più attiva.");
        }

        var outcome = await DropOnExtensionAsync(call.Extension, call.Phone, null, ct);
        if (outcome.Dropped == 0 && outcome.FoundCandidates)
        {
            return new HangupResult(false, 0, outcome.Error ?? "3CX ha rifiutato la chiusura della chiamata.");
        }

        var dropped = outcome.Dropped;
        registry.RemoveByInteraction(interactionId);
        await realtime.SendToOperatorAsync(
            operatorId,
            new
            {
                type = "call-ended",
                interactionId,
                caseId = call.CaseId,
                durationSeconds = 0,
                direction = nameof(CallDirection.Inbound),
                reason = "operator-hangup"
            },
            ct);
        await realtime.SendToOperatorAsync(
            operatorId,
            new { type = "call-dismissed", interactionId },
            ct);

        logger.LogInformation(
            "Operator {OperatorId} hung up inbound interaction {InteractionId} on {Extension} (dropped {Dropped}).",
            operatorId,
            interactionId,
            call.Extension,
            dropped);

        return new HangupResult(true, dropped, dropped > 0 ? null : "La chiamata era già terminata.");
    }

    private async Task<DropOutcome> DropOnExtensionAsync(
        string extension,
        string phone,
        long? callId,
        CancellationToken ct)
    {
        // XAPI ActiveCalls can see user extensions even when Call Control
        // participants only expose the application DN.
        var active = await activeCalls.GetActiveCallsAsync(ct);
        var match = active is null
            ? null
            : ActiveCallsService.Find(active, extension, phone);
        if (match is not null && await activeCalls.DropCallAsync(match.Id, ct))
        {
            return new DropOutcome(1, true, null);
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            JsonElement? response;
            try
            {
                response = await gateway.RequestAsync(
                    $"/callcontrol/{extension}/participants",
                    null,
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not read participants on {Extension}.", extension);
                return new DropOutcome(0, false, "Impossibile leggere le chiamate dal PBX.");
            }

            var participants = ParseParticipants(response, extension);
            if (participants.Count == 0)
            {
                if (attempt < 2)
                {
                    await Task.Delay(700, ct);
                    continue;
                }

                return new DropOutcome(0, false, null);
            }

            var phoneDigits = Digits(phone);
            var matching = participants
                .Where(x => Digits(x.CallerId) == phoneDigits)
                .ToList();
            var candidates = matching.Count > 0 ? matching : participants;

            // Prefer the internal leg (no party_dn / has a device).
            var ordered = candidates
                .OrderBy(x => x.PartyDn is null ? 0 : 1)
                .ToList();

            foreach (var participant in ordered)
            {
                try
                {
                    await gateway.RequestAsync(
                        $"/callcontrol/{extension}/participants/{participant.Id}/drop",
                        new { },
                        ct);
                    return new DropOutcome(1, true, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(
                        ex,
                        "Drop of participant {ParticipantId} on {Extension} failed.",
                        participant.Id,
                        extension);
                }
            }

            return new DropOutcome(0, true, "3CX ha rifiutato il comando di chiusura.");
        }

        return new DropOutcome(0, false, null);
    }

    private static List<Participant> ParseParticipants(JsonElement? response, string extension)
    {
        var result = new List<Participant>();
        if (response is not { ValueKind: JsonValueKind.Array } entries)
        {
            return result;
        }

        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("dn", out var dn)
                || dn.ValueKind != JsonValueKind.String
                || !string.Equals(dn.GetString(), extension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!entry.TryGetProperty("participants", out var participants)
                || participants.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var participant in participants.EnumerateArray())
            {
                if (participant.TryGetProperty("id", out var idElement)
                    && idElement.TryGetInt32(out var id))
                {
                    result.Add(new Participant(
                        id,
                        ReadString(participant, "status"),
                        ReadString(participant, "party_dn"),
                        ReadString(participant, "party_caller_id")));
                }
            }
        }

        return result;
    }

    private static string Digits(string? value) =>
        new((value ?? string.Empty).Where(char.IsDigit).ToArray());

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private sealed record DropOutcome(int Dropped, bool FoundCandidates, string? Error);

    private sealed record Participant(int Id, string? Status, string? PartyDn, string? CallerId);
}
