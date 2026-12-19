using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CallCenter.PbxEdge;

/// <summary>
/// Latest XAPI ActiveCalls snapshot and when it was fetched.
/// </summary>
public sealed record ActiveCallsSnapshot(
    JsonElement? Calls,
    DateTime FetchedAtUtc,
    string? Error)
{
    public bool HasValue => Calls is { ValueKind: JsonValueKind.Array };
}

/// <summary>
/// Single owner of the periodic XAPI ActiveCalls read. Previously every tracked
/// call (inbound and outbound) issued its own 1-second request, so N concurrent
/// calls produced N requests/s, each returning the whole collection. This monitor
/// polls once per interval only while at least one tracker holds a lease (zero
/// requests when idle), keeps the snapshot and wakes up immediately when Call
/// Control signals a change.
/// </summary>
public sealed class ActiveCallsMonitor(
    ActiveCallsService activeCalls,
    IOptions<TelephonyOptions> options,
    ILogger<ActiveCallsMonitor> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxFailureDelay = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _wake = new(0, 1);
    private ActiveCallsSnapshot _current = new(null, DateTime.MinValue, null);
    private int _consumers;

    /// <summary>Most recent snapshot, possibly stale. Use <see cref="TryGetFresh"/>.</summary>
    public ActiveCallsSnapshot Current => Volatile.Read(ref _current);

    /// <summary>
    /// Returns the snapshot only when it is recent enough to be trusted. When
    /// this returns false the callers keep their existing fallback (Call
    /// Control participants, or no-leg grace) instead of acting on stale data.
    /// </summary>
    public bool TryGetFresh(out JsonElement? calls)
    {
        var snapshot = Current;
        if (snapshot.HasValue
            && DateTime.UtcNow - snapshot.FetchedAtUtc <= FreshFor)
        {
            calls = snapshot.Calls;
            return true;
        }

        calls = null;
        return false;
    }

    /// <summary>
    /// Returns the fresh monitor snapshot when available; otherwise performs a
    /// direct XAPI ActiveCalls read for callers that can wait for one.
    /// </summary>
    public async Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct)
    {
        if (TryGetFresh(out var cached) && cached is { } fresh)
        {
            return fresh;
        }

        return await activeCalls.GetActiveCallsAsync(ct);
    }

    /// <summary>
    /// Asks the monitor to poll on the next loop instead of waiting for the
    /// interval. Safe to call from any thread and before the service starts.
    /// </summary>
    public void TriggerRefresh()
    {
        try
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // Another caller already queued a refresh.
        }
    }

    /// <summary>
    /// Registers a caller that needs live state. The monitor polls only while
    /// at least one lease is alive; when the last one is disposed the polling
    /// stops and the next <see cref="Subscribe"/> wakes it immediately.
    /// </summary>
    public IDisposable Subscribe()
    {
        Interlocked.Increment(ref _consumers);
        TriggerRefresh();
        return new Lease(this);
    }

    private void Unsubscribe()
    {
        if (Interlocked.Decrement(ref _consumers) == 0)
        {
            TriggerRefresh();
        }
    }

    private sealed class Lease(ActiveCallsMonitor owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Unsubscribe();
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.IsConfigured)
        {
            logger.LogInformation("ActiveCalls monitor not started: telephony is not configured.");
            return;
        }

        var delay = PollInterval;

        while (!stoppingToken.IsCancellationRequested)
        {
            if (Volatile.Read(ref _consumers) == 0)
            {
                try
                {
                    // No tracked calls: sleep until a lease is taken or a Call
                    // Control event wakes us. No XAPI request is made.
                    await _wake.WaitAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            var success = false;

            try
            {
                var calls = await activeCalls.GetActiveCallsAsync(stoppingToken);
                if (calls is { ValueKind: JsonValueKind.Array })
                {
                    Volatile.Write(
                        ref _current,
                        new ActiveCallsSnapshot(calls, DateTime.UtcNow, null));
                    success = true;
                }
                else
                {
                    var previous = Current;
                    Volatile.Write(
                        ref _current,
                        previous with { Error = "ActiveCalls unavailable" });
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "ActiveCalls poll failed.");
                var previous = Current;
                Volatile.Write(ref _current, previous with { Error = ex.Message });
            }

            // Back off on repeated failures so a PBX outage does not turn into
            // one warning (and one request) per second.
            delay = success
                ? PollInterval
                : TimeSpan.FromSeconds(Math.Min(
                    MaxFailureDelay.TotalSeconds,
                    delay.TotalSeconds * 2));

            try
            {
                // A Call Control participant event releases this immediately.
                await _wake.WaitAsync(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
