using System.Text.Json;
using CallCenter.Contracts.Pbx;

namespace CallCenter.PbxEdge;

/// <summary>
/// Edge-side Call Control participant reads and routing. Owns the 3CX request
/// paths and response shaping so the request dispatcher only maps envelope
/// payloads to collaborator calls and results or failures back to envelopes.
/// </summary>
public sealed class CallControlParticipantService(ITelephonyGateway gateway)
{
    public async Task<PbxParticipantsResult> GetParticipantsAsync(
        PbxGetParticipantsQuery query,
        CancellationToken ct)
    {
        JsonElement? filtered = null;
        JsonElement? all = null;

        if (!string.IsNullOrWhiteSpace(query.Extension))
        {
            filtered = await gateway.RequestAsync(
                $"/callcontrol/{Uri.EscapeDataString(query.Extension)}/participants",
                null,
                ct);
        }

        if (query.All)
        {
            all = await gateway.RequestAsync("/callcontrol", null, ct);
        }

        return new PbxParticipantsResult(filtered, all);
    }

    public async Task<PbxParticipantSnapshot?> GetParticipantAsync(
        string dn,
        int participantId,
        CancellationToken ct)
    {
        var response = await gateway.RequestAsync(
            $"/callcontrol/{Uri.EscapeDataString(dn)}/participants/{participantId}",
            null,
            ct);
        if (response is not { ValueKind: JsonValueKind.Object } participant)
        {
            return null;
        }

        return new PbxParticipantSnapshot(
            ReadInt(participant, "id"),
            ReadLong(participant, "callid"),
            ReadString(participant, "status"),
            ReadString(participant, "party_did"),
            ReadString(participant, "party_caller_id"),
            ReadString(participant, "party_caller_name"),
            ReadString(participant, "dn"),
            ReadString(participant, "originated_by_dn"),
            ReadString(participant, "party_dn"),
            ReadString(participant, "party_dn_type")
        );
    }

    public async Task<PbxRoutedResult?> RouteAsync(
        PbxRouteParticipantCommand command,
        CancellationToken ct)
    {
        var response = await gateway.RequestAsync(
            $"/callcontrol/{Uri.EscapeDataString(command.AppDn)}/participants/{command.ParticipantId}/routeto",
            new
            {
                destination = command.Destination,
                reason = "BasedOnDID",
                timeout = 60,
            },
            ct
        );

        if (
            response is not { ValueKind: JsonValueKind.Object } document
            || !document.TryGetProperty("result", out var result)
            || result.ValueKind != JsonValueKind.Object
        )
        {
            return null;
        }

        return new PbxRoutedResult(ReadInt(result, "id"), ReadLong(result, "callid"));
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number)
            ? number
            : null;

    private static long? ReadLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;
}
