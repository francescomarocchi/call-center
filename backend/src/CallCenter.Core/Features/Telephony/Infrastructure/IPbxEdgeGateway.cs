using System.Text.Json;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

public sealed class PbxEdgeRequestException(
    string? errorCode,
    string message,
    IReadOnlyDictionary<string, string[]>? validationErrors = null
) : Exception(message)
{
    public string? ErrorCode { get; } = errorCode;
    public IReadOnlyDictionary<string, string[]>? ValidationErrors { get; } = validationErrors;
}

/// <summary>
/// Core-facing command/query port to the PBX edge. The implementation only
/// speaks transport-neutral message envelopes (in-memory today, SQS later);
/// no core service touches a PBX edge implementation directly.
/// </summary>
public interface IPbxEdgeGateway
{
    Task MakeOutboundCallAsync(PbxMakeOutboundCallCommand command, CancellationToken ct);

    Task<PbxDropCallResult> DropCallAsync(PbxDropCallCommand command, CancellationToken ct);

    Task<PbxRoutedResult?> RouteParticipantAsync(
        PbxRouteParticipantCommand command,
        CancellationToken ct
    );

    Task StartInboundTrackingAsync(PbxStartInboundTrackingCommand command, CancellationToken ct);

    Task SetTrackedCallCaseAsync(PbxSetTrackedCallCaseCommand command, CancellationToken ct);

    Task<PbxParticipantSnapshot?> GetParticipantAsync(
        PbxGetParticipantQuery query,
        CancellationToken ct
    );

    Task<PbxParticipantsResult> GetParticipantsAsync(
        PbxGetParticipantsQuery query,
        CancellationToken ct
    );

    Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct);

    Task<PbxQueueCatalogResult> GetQueueCatalogAsync(CancellationToken ct);

    Task<PbxQueueDto> ReplaceQueueAgentsAsync(
        PbxReplaceQueueAgentsCommand command,
        CancellationToken ct
    );

    Task<bool> SetQueueStatusAsync(PbxSetQueueStatusCommand command, CancellationToken ct);

    Task<IReadOnlyList<JsonElement>> FetchCdrRowsAsync(
        PbxFetchCdrPageQuery query,
        CancellationToken ct
    );
}
