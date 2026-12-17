using System.Text.Json;

namespace CallCenter.Contracts.Pbx;

/// <summary>Normalized events emitted by the on-prem PBX edge.</summary>
public static class PbxEventTypes
{
    public const string TelephonyStatus = "telephony.status";
    public const string InboundArrived = "call.inbound.arrived";
    public const string InboundRouted = "call.inbound.routed";
    public const string QueueCallDelivered = "call.queue.delivered";
    public const string CallStateChanged = "call.state.changed";
    public const string CallEnded = "call.ended";
    public const string OutboundStarted = "call.outbound.started";
    public const string OutboundStateChanged = "call.outbound.state";
    public const string RoutingAlert = "routing.alert";
    public const string QueueAgentsChanged = "pbx.queue.agents";
}

/// <summary>Commands sent from the serverless core to the PBX edge.</summary>
public static class PbxCommandTypes
{
    public const string RouteInbound = "pbx.call.route";
    public const string MakeOutbound = "pbx.call.make";
    public const string DropCall = "pbx.call.drop";
    public const string QueryParticipants = "pbx.participants.query";
    public const string SetQueueStatus = "pbx.queue.status";
    public const string ReplaceQueueAgents = "pbx.queue.agents.replace";
    public const string FetchCdrPage = "pbx.cdr.fetch";
}

/// <summary>
/// Edge -> core event envelope. Delivery is at-least-once: consumers must
/// deduplicate by <paramref name="EventId"/> and ignore stale
/// <paramref name="Sequence"/> values per call.
/// </summary>
public sealed record PbxEventEnvelope(
    string EventId,
    string Type,
    int Version,
    DateTime OccurredAtUtc,
    string? CorrelationId = null,
    int? OperatorId = null,
    long? CallId = null,
    int? ParticipantId = null,
    long? Sequence = null,
    JsonElement? Payload = null);

/// <summary>
/// Core -> edge command envelope. Commands carry their own timeout so a stale
/// command can be discarded instead of executed after a reconnect.
/// </summary>
public sealed record PbxCommandEnvelope(
    string CommandId,
    string Type,
    int Version,
    DateTime RequestedAtUtc,
    int TimeoutMs,
    JsonElement? Payload = null);
