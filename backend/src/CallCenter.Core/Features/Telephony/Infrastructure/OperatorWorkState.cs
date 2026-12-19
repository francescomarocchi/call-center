using System.Globalization;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>
/// Availability window for after-call work, stored in the shared state store so
/// routing on any instance sees the lock. It is intentionally separate from
/// <c>call_records</c>: the call is over, but the operator must not receive
/// another backend-routed call while writing the wrap-up.
/// </summary>
public sealed class OperatorWorkState(ISharedStateStore store)
{
    private const string Prefix = "workstate:";

    private static string Key(int operatorId) => $"{Prefix}{operatorId}";

    public Task BeginWrapUpAsync(int operatorId, TimeSpan duration, CancellationToken ct = default)
    {
        if (duration <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        var until = DateTime.UtcNow.Add(duration);
        return store.SetAsync(
            Key(operatorId),
            until.ToString("O", CultureInfo.InvariantCulture),
            duration,
            ct
        );
    }

    public Task EndWrapUpAsync(int operatorId, CancellationToken ct = default) =>
        store.TryRemoveAsync(Key(operatorId), ct);

    public async Task<bool> IsWrappingUpAsync(int operatorId, CancellationToken ct = default)
    {
        var raw = await store.GetAsync(Key(operatorId), ct);
        if (raw is null)
        {
            return false;
        }

        return DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var until
            )
            && until > DateTime.UtcNow;
    }

    public async Task<DateTime?> WrapUpUntilAsync(int operatorId, CancellationToken ct = default)
    {
        var raw = await store.GetAsync(Key(operatorId), ct);
        if (raw is null)
        {
            return null;
        }

        return
            DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var until
            )
            && until > DateTime.UtcNow
            ? until
            : null;
    }
}
