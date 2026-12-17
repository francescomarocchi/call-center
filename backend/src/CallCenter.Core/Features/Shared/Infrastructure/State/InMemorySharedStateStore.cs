using CallCenter.Contracts;

namespace CallCenter.Core.Features.Shared.Infrastructure.State;

/// <summary>
/// Process-local implementation of <see cref="ISharedStateStore"/> for unit
/// tests and single-process development. Production uses the MySQL/Redis-backed
/// implementation registered in Program.
/// </summary>
public sealed class InMemorySharedStateStore : ISharedStateStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            CleanupExpired(DateTime.UtcNow);
            return Task.FromResult(_entries.TryGetValue(key, out var entry) ? entry.Value : null);
        }
    }

    public Task SetAsync(
        string key,
        string value,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            CleanupExpired(now);
            _entries[key] = new Entry(value, ttl is null ? null : now.Add(ttl.Value));
            return Task.CompletedTask;
        }
    }

    public Task<bool> TryRemoveAsync(string key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            CleanupExpired(now);
            return Task.FromResult(_entries.Remove(key));
        }
    }

    public Task<IReadOnlyList<CallCenter.Contracts.SharedStateEntry>> ListAsync(
        string prefix,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            CleanupExpired(DateTime.UtcNow);
            IReadOnlyList<CallCenter.Contracts.SharedStateEntry> result = _entries
                .Where(x => x.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new CallCenter.Contracts.SharedStateEntry(x.Key, x.Value.Value, x.Value.ExpiresAtUtc))
                .ToList();
            return Task.FromResult(result);
        }
    }

    private void CleanupExpired(DateTime now)
    {
        var expired = _entries
            .Where(x => x.Value.ExpiresAtUtc is not null && x.Value.ExpiresAtUtc <= now)
            .Select(x => x.Key)
            .ToList();
        foreach (var key in expired)
        {
            _entries.Remove(key);
        }
    }

    private sealed record Entry(string Value, DateTime? ExpiresAtUtc);
}
