using System.Text.Json;
using CallCenter.Contracts.Messaging;
using CallCenter.Contracts.Pbx;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>
/// Translates core interactions into PBX command/query envelopes. The actual
/// transport is injected as <see cref="IPbxCommandClient"/> /
/// <see cref="IPbxQueryClient"/>, so replacing the in-memory queue with SQS
/// does not change any core feature code.
/// </summary>
public sealed class PbxEdgeGateway(
    IPbxCommandClient commands,
    IPbxQueryClient queries) : IPbxEdgeGateway
{
    public async Task MakeOutboundCallAsync(PbxMakeOutboundCallCommand command, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Command(PbxCommandTypes.MakeOutbound, command);
        var response = await commands.SendAsync(envelope, ct);
        EnsureOk(response, envelope.Type);
    }

    public async Task<PbxDropCallResult> DropCallAsync(PbxDropCallCommand command, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Command(PbxCommandTypes.DropCall, command);
        var response = await commands.SendAsync(envelope, ct);
        return Read<PbxDropCallResult>(response, envelope.Type)!;
    }

    public async Task<PbxRoutedResult?> RouteParticipantAsync(PbxRouteParticipantCommand command, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Command(PbxCommandTypes.RouteInbound, command);
        var response = await commands.SendAsync(envelope, ct);
        return Read<PbxRoutedResult>(response, envelope.Type);
    }

    public async Task StartInboundTrackingAsync(PbxStartInboundTrackingCommand command, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Command(PbxCommandTypes.StartInboundTracking, command);
        var response = await commands.SendAsync(envelope, ct);
        EnsureOk(response, envelope.Type);
    }

    public async Task SetTrackedCallCaseAsync(PbxSetTrackedCallCaseCommand command, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Command(PbxCommandTypes.SetTrackedCallCase, command);
        var response = await commands.SendAsync(envelope, ct);
        EnsureOk(response, envelope.Type);
    }

    public async Task<PbxParticipantSnapshot?> GetParticipantAsync(PbxGetParticipantQuery query, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Query(PbxQueryTypes.GetParticipant, query);
        var response = await queries.QueryAsync(envelope, ct);
        return Read<PbxParticipantSnapshot>(response, envelope.Type);
    }

    public async Task<PbxParticipantsResult> GetParticipantsAsync(PbxGetParticipantsQuery query, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Query(PbxQueryTypes.GetParticipants, query);
        var response = await queries.QueryAsync(envelope, ct);
        return Read<PbxParticipantsResult>(response, envelope.Type)!;
    }

    public async Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Query(PbxQueryTypes.GetActiveCalls, new PbxGetActiveCallsQuery());
        var response = await queries.QueryAsync(envelope, ct);
        if (!response.Ok)
        {
            return null;
        }

        var payload = Read<PbxActiveCallsResult>(response, envelope.Type);
        return payload?.Calls;
    }

    public async Task<PbxQueueCatalogResult> GetQueueCatalogAsync(CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Query(PbxQueryTypes.GetQueueCatalog, new PbxGetQueueCatalogQuery());
        var response = await queries.QueryAsync(envelope, ct);
        return Read<PbxQueueCatalogResult>(response, envelope.Type)!;
    }

    public async Task<PbxQueueDto> ReplaceQueueAgentsAsync(PbxReplaceQueueAgentsCommand command, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Command(PbxCommandTypes.ReplaceQueueAgents, command);
        var response = await commands.SendAsync(envelope, ct);
        return Read<PbxQueueDto>(response, envelope.Type)!;
    }

    public async Task<bool> SetQueueStatusAsync(PbxSetQueueStatusCommand command, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Command(PbxCommandTypes.SetQueueStatus, command);
        var response = await commands.SendAsync(envelope, ct);
        if (!response.Ok)
        {
            return false;
        }

        return Read<PbxSetQueueStatusResult>(response, envelope.Type)?.Updated == true;
    }

    public async Task<IReadOnlyList<JsonElement>> FetchCdrRowsAsync(PbxFetchCdrPageQuery query, CancellationToken ct)
    {
        var envelope = PbxMessageSerializer.Query(PbxQueryTypes.FetchCdrPage, query);
        var response = await queries.QueryAsync(envelope, ct);
        var result = Read<PbxCdrPageResult>(response, envelope.Type);
        return result?.Rows ?? [];
    }

    private static T? Read<T>(PbxResponseEnvelope response, string type)
    {
        if (!response.Ok)
        {
            throw new PbxEdgeRequestException(
                response.ErrorCode,
                string.IsNullOrWhiteSpace(response.Error)
                    ? $"PBX edge rejected '{type}'."
                    : response.Error,
                response.ValidationErrors);
        }

        return PbxMessageSerializer.FromPayload<T>(response.Payload);
    }

    private static void EnsureOk(PbxResponseEnvelope response, string type)
    {
        if (!response.Ok)
        {
            throw new PbxEdgeRequestException(
                response.ErrorCode,
                string.IsNullOrWhiteSpace(response.Error)
                    ? $"PBX edge rejected '{type}'."
                    : response.Error,
                response.ValidationErrors);
        }
    }
}
