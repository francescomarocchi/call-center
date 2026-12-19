using System.Text.Json;
using CallCenter.Contracts.Messaging;
using CallCenter.Contracts.Pbx;

namespace CallCenter.PbxEdge;

/// <summary>
/// Edge-side dispatcher for core commands/queries. It exposes 3CX transport
/// operations through the message bus; it never calls core services or
/// repositories directly. Payload decoding and response/error mapping live
/// here; transport work is delegated to focused edge collaborators.
/// </summary>
public sealed class PbxEdgeRequestDispatcher(
    InboundCallTracker inboundTracker,
    OutboundCallService outbound,
    CallDropService drop,
    ActiveCallsMonitor activeCalls,
    CallControlParticipantService participants,
    QueueDirectoryService queueDirectory,
    QueueStatusService queueStatus,
    ThreeCxCdrReportSource cdr,
    ILogger<PbxEdgeRequestDispatcher> logger
) : IPbxCommandHandler, IPbxQueryHandler
{
    public async Task<PbxResponseEnvelope> HandleAsync(
        PbxCommandEnvelope command,
        CancellationToken ct = default
    )
    {
        try
        {
            switch (command.Type)
            {
                case PbxCommandTypes.MakeOutbound:
                {
                    var payload = Read<PbxMakeOutboundCallCommand>(command.Payload);
                    await outbound.StartAsync(payload, ct);
                    return Ok(command.CommandId);
                }

                case PbxCommandTypes.DropCall:
                {
                    var payload = Read<PbxDropCallCommand>(command.Payload);
                    var result = await drop.DropAsync(payload, ct);
                    return Ok(command.CommandId, result);
                }

                case PbxCommandTypes.RouteInbound:
                {
                    var payload = Read<PbxRouteParticipantCommand>(command.Payload);
                    var routed = await participants.RouteAsync(payload, ct);
                    return Ok(command.CommandId, routed);
                }

                case PbxCommandTypes.StartInboundTracking:
                {
                    var payload = Read<PbxStartInboundTrackingCommand>(command.Payload);
                    inboundTracker.Start(payload);
                    return Ok(command.CommandId);
                }

                case PbxCommandTypes.SetTrackedCallCase:
                {
                    var payload = Read<PbxSetTrackedCallCaseCommand>(command.Payload);
                    inboundTracker.SetCase(payload.RecordId, payload.CaseId);
                    return Ok(command.CommandId);
                }

                case PbxCommandTypes.SetQueueStatus:
                {
                    var payload = Read<PbxSetQueueStatusCommand>(command.Payload);
                    var updated = await queueStatus.SetQueueStatusAsync(
                        payload.Extension,
                        payload.LoggedIn,
                        ct
                    );
                    return Ok(command.CommandId, new PbxSetQueueStatusResult(updated));
                }

                case PbxCommandTypes.ReplaceQueueAgents:
                {
                    var payload = Read<PbxReplaceQueueAgentsCommand>(command.Payload);
                    var queue = await queueDirectory.SetQueueAgentsAsync(
                        payload.Number,
                        payload.Agents,
                        ct
                    );
                    return Ok(command.CommandId, queue);
                }

                default:
                    return Fail(
                        command.CommandId,
                        "unknown_command",
                        $"Unknown PBX command '{command.Type}'."
                    );
            }
        }
        catch (EdgeQueueNotFoundException ex)
        {
            return Fail(command.CommandId, "queue_not_found", ex.Message);
        }
        catch (EdgeQueueAgentValidationException ex)
        {
            return new PbxResponseEnvelope(
                command.CommandId,
                Ok: false,
                ErrorCode: "queue_validation",
                Error: ex.Message,
                ValidationErrors: ex.Errors
            );
        }
        catch (ThreeCxException ex)
        {
            return Fail(command.CommandId, "pbx_error", ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "PBX command {CommandType} failed.", command.Type);
            return Fail(command.CommandId, "pbx_error", ex.Message);
        }
    }

    public async Task<PbxResponseEnvelope> HandleAsync(
        PbxQueryEnvelope query,
        CancellationToken ct = default
    )
    {
        try
        {
            switch (query.Type)
            {
                case PbxQueryTypes.GetParticipant:
                {
                    var payload = Read<PbxGetParticipantQuery>(query.Payload);
                    var participant = await participants.GetParticipantAsync(
                        payload.Dn,
                        payload.ParticipantId,
                        ct
                    );
                    return Ok(query.QueryId, participant);
                }

                case PbxQueryTypes.GetParticipants:
                {
                    var payload = Read<PbxGetParticipantsQuery>(query.Payload);
                    var result = await participants.GetParticipantsAsync(payload, ct);
                    return Ok(query.QueryId, result);
                }

                case PbxQueryTypes.GetActiveCalls:
                {
                    var calls = await activeCalls.GetActiveCallsAsync(ct);
                    if (calls is null)
                    {
                        return Fail(
                            query.QueryId,
                            "activecalls_unavailable",
                            "XAPI ActiveCalls unavailable."
                        );
                    }

                    return Ok(query.QueryId, new PbxActiveCallsResult(calls));
                }

                case PbxQueryTypes.GetQueueCatalog:
                {
                    var catalog = await queueDirectory.GetCatalogAsync(ct);
                    return Ok(query.QueryId, catalog);
                }

                case PbxQueryTypes.FetchCdrPage:
                {
                    var payload = Read<PbxFetchCdrPageQuery>(query.Payload);
                    var rows = await cdr.FetchRowsAsync(
                        payload.FromUtc,
                        payload.ToUtc,
                        payload.PageSize,
                        payload.MaxPages,
                        ct
                    );
                    return Ok(query.QueryId, new PbxCdrPageResult(rows));
                }

                default:
                    return Fail(
                        query.QueryId,
                        "unknown_query",
                        $"Unknown PBX query '{query.Type}'."
                    );
            }
        }
        catch (ThreeCxException ex)
        {
            return Fail(query.QueryId, "pbx_error", ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "PBX query {QueryType} failed.", query.Type);
            return Fail(query.QueryId, "pbx_error", ex.Message);
        }
    }

    private static T Read<T>(JsonElement? payload)
    {
        var value = PbxMessageSerializer.FromPayload<T>(payload);
        return value is not null
            ? value
            : throw new ThreeCxException($"Missing payload for PBX message.");
    }

    private static PbxResponseEnvelope Ok<T>(string correlationId, T payload) =>
        new(correlationId, Ok: true, Payload: PbxMessageSerializer.ToPayload(payload));

    private static PbxResponseEnvelope Ok(string correlationId) => new(correlationId, Ok: true);

    private static PbxResponseEnvelope Fail(string correlationId, string code, string error) =>
        new(correlationId, Ok: false, ErrorCode: code, Error: error);
}
