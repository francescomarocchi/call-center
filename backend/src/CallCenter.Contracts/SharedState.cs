namespace CallCenter.Contracts;

public sealed record SharedStateEntry(string Key, string Value, DateTime? ExpiresAtUtc);

/// <summary>
/// Small key/value state store for cross-request/cross-instance state
/// (registries, prompts, presences, runtime settings). Implemented today on
/// MySQL; the same contract maps directly to Redis or DynamoDB.
/// </summary>
public interface ISharedStateStore
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);

    Task SetAsync(string key, string value, TimeSpan? ttl = null, CancellationToken ct = default);

    /// <summary>Atomically removes a live entry; false if missing or expired.</summary>
    Task<bool> TryRemoveAsync(string key, CancellationToken ct = default);

    Task<IReadOnlyList<SharedStateEntry>> ListAsync(string prefix, CancellationToken ct = default);
}

/// <summary>
/// Operator online presence shared across core instances and the realtime
/// transport. Each connection has its own TTL-backed entry so closing one tab
/// does not mark the operator offline while another session is alive.
/// Written only by server-side transport adapters (local WebSocket hub today;
/// managed notification connect/disconnect hooks later), never by the browser.
/// </summary>
public interface IOperatorPresence
{
    Task OnlineAsync(int operatorId, string connectionId, CancellationToken ct = default);

    Task HeartbeatAsync(int operatorId, string connectionId, CancellationToken ct = default);

    Task OfflineAsync(int operatorId, string connectionId, CancellationToken ct = default);

    Task<bool> IsOnlineAsync(int operatorId, CancellationToken ct = default);
}
