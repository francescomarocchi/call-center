using System.Text.Json;
using CallCenter.Contracts;
using CallCenter.Contracts.Serialization;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

public sealed record IncomingCallView(
    int ParticipantId,
    long CallId,
    string Phone,
    string CallerName,
    string Did,
    string Status,
    DateTime AtUtc,
    int? CaseId,
    string? ExternalRef,
    string? FirstName,
    string? LastName,
    string? TaxCode,
    int OperatorId,
    string OperatorName,
    string Extension,
    string Reason,
    Guid? InteractionId = null,
    long? RecordId = null);

/// <summary>
/// Last routed incoming call per operator, so a reconnecting browser still
/// receives the notification it missed. Backed by the shared state store.
/// </summary>
public sealed class IncomingCallRegistry(ISharedStateStore store)
{
    private const string Prefix = "incoming:";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(4);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }

    private static string KeyFor(IncomingCallView call) =>
        call.InteractionId is Guid interactionId
            ? interactionId.ToString("N")
            : $"participant:{call.ParticipantId}";

    private static string StorageKey(IncomingCallView call) => $"{Prefix}{KeyFor(call)}";

    public Task SetAsync(IncomingCallView call, CancellationToken ct = default) =>
        store.SetAsync(
            StorageKey(call),
            JsonSerializer.Serialize(call, JsonOptions),
            Ttl,
            ct);

    public async Task RemoveByParticipantAsync(int participantId, CancellationToken ct = default)
    {
        foreach (var entry in await store.ListAsync(Prefix, ct))
        {
            if (Deserialize(entry.Value) is { } call && call.ParticipantId == participantId)
            {
                await store.TryRemoveAsync(entry.Key, ct);
            }
        }
    }

    public Task<bool> RemoveByInteractionAsync(Guid interactionId, CancellationToken ct = default) =>
        store.TryRemoveAsync($"{Prefix}{interactionId:N}", ct);

    public async Task RemoveByOperatorAsync(int operatorId, CancellationToken ct = default)
    {
        foreach (var entry in await store.ListAsync(Prefix, ct))
        {
            if (Deserialize(entry.Value) is { } call && call.OperatorId == operatorId)
            {
                await store.TryRemoveAsync(entry.Key, ct);
            }
        }
    }

    public async Task<IReadOnlyList<IncomingCallView>> ForAsync(
        int operatorId,
        CancellationToken ct = default)
    {
        var result = new List<IncomingCallView>();
        foreach (var entry in await store.ListAsync(Prefix, ct))
        {
            if (Deserialize(entry.Value) is { } call && call.OperatorId == operatorId)
            {
                result.Add(call);
            }
        }

        return result;
    }

    private static IncomingCallView? Deserialize(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<IncomingCallView>(value, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
