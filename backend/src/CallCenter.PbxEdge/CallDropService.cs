using System.Text.Json;
using CallCenter.Contracts.Pbx;

namespace CallCenter.PbxEdge;

/// <summary>
/// PBX-edge drop primitive: closes the active 3CX leg for an extension using
/// XAPI DropCall first and Call Control participant drop as fallback. All
/// ledger/realtime decisions are made by the core.
/// </summary>
public sealed class CallDropService(
    ITelephonyGateway gateway,
    ActiveCallsService activeCalls,
    ILogger<CallDropService> logger)
{
    public async Task<PbxDropCallResult> DropAsync(PbxDropCallCommand command, CancellationToken ct)
    {
        var extension = command.Extension;
        var phone = command.Phone;

        if (command.CallId is long activeCallId
            && activeCallId is > 0 and <= int.MaxValue
            && await activeCalls.DropCallAsync((int)activeCallId, ct))
        {
            return new PbxDropCallResult(1, true, null);
        }

        // XAPI ActiveCalls can see user extensions even when Call Control
        // participants only expose the application DN.
        var active = await activeCalls.GetActiveCallsAsync(ct);
        var match = active is null
            ? null
            : ActiveCallsService.Find(active, extension, phone);
        if (match is not null && await activeCalls.DropCallAsync(match.Id, ct))
        {
            return new PbxDropCallResult(1, true, null);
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
                return new PbxDropCallResult(0, false, "Impossibile leggere le chiamate dal PBX.");
            }

            var participants = ParseParticipants(response, extension);
            if (participants.Count == 0)
            {
                if (attempt < 2)
                {
                    await Task.Delay(700, ct);
                    continue;
                }

                return new PbxDropCallResult(0, false, null);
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
                    return new PbxDropCallResult(1, true, null);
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

            return new PbxDropCallResult(0, true, "3CX ha rifiutato il comando di chiusura.");
        }

        return new PbxDropCallResult(0, false, null);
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

    private sealed record Participant(int Id, string? Status, string? PartyDn, string? CallerId);
}
