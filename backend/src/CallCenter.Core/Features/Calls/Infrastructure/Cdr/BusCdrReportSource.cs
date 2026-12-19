using System.Text.Json;
using CallCenter.Contracts.Pbx;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Calls.Infrastructure.Cdr;

public interface ICdrReportSource
{
    Task<IReadOnlyList<JsonElement>> FetchRowsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int pageSize,
        int maxPages,
        CancellationToken ct);
}

/// <summary>
/// CDR fetch through the PBX edge query channel. The core never reaches 3CX
/// directly; the edge polls the report endpoint locally and returns raw rows.
/// </summary>
public sealed class BusCdrReportSource(IPbxEdgeGateway edge) : ICdrReportSource
{
    public Task<IReadOnlyList<JsonElement>> FetchRowsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int pageSize,
        int maxPages,
        CancellationToken ct) =>
        edge.FetchCdrRowsAsync(new PbxFetchCdrPageQuery(fromUtc, toUtc, pageSize, maxPages), ct);
}
