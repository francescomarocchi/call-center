using CallCenter.Contracts;

namespace CallCenter.Core.Features.Shared.Infrastructure.State;

/// <summary>
/// Presence backed by the shared state store. One key per live realtime
/// connection with a TTL comfortably above the 20 s client heartbeat.
/// </summary>
public sealed class SharedOperatorPresence(ISharedStateStore store) : IOperatorPresence
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(90);

    public Task OnlineAsync(int operatorId, string connectionId, CancellationToken ct = default) =>
        store.SetAsync(Key(operatorId, connectionId), "1", Ttl, ct);

    public Task HeartbeatAsync(int operatorId, string connectionId, CancellationToken ct = default) =>
        store.SetAsync(Key(operatorId, connectionId), "1", Ttl, ct);

    public Task OfflineAsync(int operatorId, string connectionId, CancellationToken ct = default) =>
        store.TryRemoveAsync(Key(operatorId, connectionId), ct);

    public async Task<bool> IsOnlineAsync(int operatorId, CancellationToken ct = default)
    {
        var entries = await store.ListAsync(Prefix(operatorId), ct);
        return entries.Count > 0;
    }

    private static string Prefix(int operatorId) => $"presence:{operatorId}:";

    private static string Key(int operatorId, string connectionId) =>
        $"{Prefix(operatorId)}{connectionId}";
}
