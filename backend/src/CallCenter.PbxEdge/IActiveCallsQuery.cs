using System.Text.Json;

namespace CallCenter.PbxEdge;

/// <summary>Read-only ActiveCalls query used by diagnostics; remote edge can serve the same contract.</summary>
public interface IActiveCallsQuery
{
    bool TryGetFresh(out JsonElement? calls);

    Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct);
}

public sealed class ActiveCallsQuery(
    ActiveCallsMonitor monitor,
    ActiveCallsService activeCalls) : IActiveCallsQuery
{
    public bool TryGetFresh(out JsonElement? calls) => monitor.TryGetFresh(out calls);

    public Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct) =>
        activeCalls.GetActiveCallsAsync(ct);
}
