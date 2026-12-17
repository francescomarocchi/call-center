using CallCenter.Contracts;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Shared.Infrastructure.State;

/// <summary>
/// MySQL implementation of the shared state contract. Uses one key/value table
/// with logical TTL expiry; swapping to Redis only requires another
/// <see cref="ISharedStateStore"/> implementation.
/// </summary>
public sealed class MySqlSharedStateStore(
    IServiceScopeFactory scopes) : ISharedStateStore
{
    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var now = DateTime.UtcNow;
        var row = await db.SharedStateEntries
            .AsNoTracking()
            .Where(x => x.Key == key && (x.ExpiresAtUtc == null || x.ExpiresAtUtc > now))
            .Select(x => x.Value)
            .FirstOrDefaultAsync(ct);
        return row;
    }

    public async Task SetAsync(
        string key,
        string value,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var now = DateTime.UtcNow;
        if (ttl is null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO shared_state (`state_key`, `value`, `expires_at_utc`, `updated_at_utc`)
                VALUES ({key}, {value}, NULL, {now})
                ON DUPLICATE KEY UPDATE
                    `value` = {value},
                    `expires_at_utc` = NULL,
                    `updated_at_utc` = {now}
                """,
                ct);
            return;
        }

        var expiresAt = now.Add(ttl.Value);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO shared_state (`state_key`, `value`, `expires_at_utc`, `updated_at_utc`)
            VALUES ({key}, {value}, {expiresAt}, {now})
            ON DUPLICATE KEY UPDATE
                `value` = {value},
                `expires_at_utc` = {expiresAt},
                `updated_at_utc` = {now}
            """,
            ct);
    }

    public async Task<bool> TryRemoveAsync(string key, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var now = DateTime.UtcNow;
        var deleted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM shared_state
            WHERE `state_key` = {key}
              AND (`expires_at_utc` IS NULL OR `expires_at_utc` > {now})
            """,
            ct);
        return deleted > 0;
    }

    public async Task<IReadOnlyList<CallCenter.Contracts.SharedStateEntry>> ListAsync(
        string prefix,
        CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var now = DateTime.UtcNow;
        return await db.SharedStateEntries
            .AsNoTracking()
            .Where(x => x.Key.StartsWith(prefix)
                && (x.ExpiresAtUtc == null || x.ExpiresAtUtc > now))
            .OrderBy(x => x.Key)
            .Select(x => new CallCenter.Contracts.SharedStateEntry(x.Key, x.Value, x.ExpiresAtUtc))
            .ToListAsync(ct);
    }
}
