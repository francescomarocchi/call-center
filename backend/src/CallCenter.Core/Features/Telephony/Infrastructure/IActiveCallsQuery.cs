using System.Text.Json;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

public interface IActiveCallsQuery
{
    Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct);
}

public sealed class BusActiveCallsQuery(IPbxEdgeGateway edge) : IActiveCallsQuery
{
    public Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct) =>
        edge.GetActiveCallsAsync(ct);
}
