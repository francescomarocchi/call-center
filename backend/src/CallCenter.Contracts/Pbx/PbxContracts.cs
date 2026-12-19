using System.Text.Json;
using System.Text.Json.Serialization;
using CallCenter.Contracts.Serialization;

namespace CallCenter.Contracts.Pbx;

/// <summary>Normalized events emitted by the on-prem PBX edge and consumed by the core.</summary>
public static class PbxEventTypes
{
    public const string TelephonyStatus = "telephony.status";
    public const string ParticipantUpserted = "pbx.participant.upserted";
    public const string ParticipantRemoved = "pbx.participant.removed";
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

/// <summary>Commands sent from the core to the PBX edge.</summary>
public static class PbxCommandTypes
{
    public const string RouteInbound = "pbx.call.route";
    public const string MakeOutbound = "pbx.call.make";
    public const string DropCall = "pbx.call.drop";
    public const string StartInboundTracking = "pbx.call.inbound.track";
    public const string SetTrackedCallCase = "pbx.call.inbound.setcase";
    public const string QueryParticipants = "pbx.participants.query";
    public const string SetQueueStatus = "pbx.queue.status";
    public const string ReplaceQueueAgents = "pbx.queue.agents.replace";
    public const string FetchCdrPage = "pbx.cdr.fetch";
}

/// <summary>Queries sent from the core to the PBX edge.</summary>
public static class PbxQueryTypes
{
    public const string GetParticipant = "pbx.participant.get";
    public const string GetParticipants = "pbx.participants.get";
    public const string GetActiveCalls = "pbx.activecalls.get";
    public const string GetQueueCatalog = "pbx.queues.get";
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

/// <summary>Core -> edge query envelope (request/response).</summary>
public sealed record PbxQueryEnvelope(
    string QueryId,
    string Type,
    int Version,
    DateTime RequestedAtUtc,
    int TimeoutMs,
    JsonElement? Payload = null);

/// <summary>Transport-neutral response for a command or query.</summary>
public sealed record PbxResponseEnvelope(
    string CorrelationId,
    bool Ok,
    string? ErrorCode = null,
    string? Error = null,
    JsonElement? Payload = null,
    IReadOnlyDictionary<string, string[]>? ValidationErrors = null);

public static class PbxMessageSerializer
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }

    public static JsonElement? ToPayload<T>(T? value) =>
        value is null ? null : JsonSerializer.SerializeToElement(value, Options);

    public static T? FromPayload<T>(JsonElement? payload) =>
        payload is null || payload.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            ? default
            : payload.Value.Deserialize<T>(Options);

    public static PbxEventEnvelope Event<T>(
        string type,
        T payload,
        int? operatorId = null,
        long? callId = null,
        int? participantId = null,
        string? correlationId = null,
        long? sequence = null) =>
        new(
            Guid.NewGuid().ToString("N"),
            type,
            ContractVersions.PbxEventEnvelope,
            DateTime.UtcNow,
            correlationId,
            operatorId,
            callId,
            participantId,
            sequence,
            ToPayload(payload));

    public static PbxCommandEnvelope Command<T>(
        string type,
        T payload,
        int timeoutMs = 15_000) =>
        new(
            Guid.NewGuid().ToString("N"),
            type,
            ContractVersions.PbxCommandEnvelope,
            DateTime.UtcNow,
            timeoutMs,
            ToPayload(payload));

    public static PbxQueryEnvelope Query<T>(
        string type,
        T payload,
        int timeoutMs = 15_000) =>
        new(
            Guid.NewGuid().ToString("N"),
            type,
            ContractVersions.PbxQueryEnvelope,
            DateTime.UtcNow,
            timeoutMs,
            ToPayload(payload));
}

// --- Edge -> core event payloads -------------------------------------------

public sealed record PbxTelephonyStatusPayload(
    bool Enabled,
    bool Connected,
    string AppDn,
    string Extension,
    string? LastError,
    DateTime UpdatedAtUtc);

public sealed record PbxParticipantEventPayload(string Dn, int ParticipantId, bool Upserted);

public sealed record PbxCallStatePayload(
    CallDirection Direction,
    long RecordId,
    int OperatorId,
    string Extension,
    string Phone,
    long? CallId,
    string Status,
    string? RawStatus,
    DateTime? AnsweredAtUtc,
    Guid? InteractionId = null,
    int? CaseId = null);

public sealed record PbxCallEndedPayload(
    CallDirection Direction,
    long RecordId,
    int OperatorId,
    string Extension,
    string Phone,
    long? CallId,
    Guid? InteractionId,
    int? CaseId,
    int? ParticipantId,
    int DurationSeconds,
    DateTime EndedAtUtc,
    DateTime? AnsweredAtUtc,
    bool Failed,
    string? Error);

public sealed record PbxOutboundStartedPayload(
    long RecordId,
    int OperatorId,
    int CaseId,
    string? ExternalRef,
    string? FirstName,
    string? LastName,
    string Phone,
    string Extension,
    DateTime StartedAtUtc);

// --- Core -> edge command payloads -----------------------------------------

public sealed record PbxMakeOutboundCallCommand(
    long RecordId,
    int OperatorId,
    string Extension,
    int CaseId,
    int InsuranceId,
    string Phone,
    string? ExternalRef,
    string? FirstName,
    string? LastName,
    DateTime StartedAtUtc);

public sealed record PbxDropCallCommand(
    string Extension,
    string Phone,
    long? CallId);

public sealed record PbxDropCallResult(int Dropped, bool FoundCandidates, string? Error);

public sealed record PbxRouteParticipantCommand(
    string AppDn,
    int ParticipantId,
    string Destination);

public sealed record PbxRoutedResult(int? ParticipantId, long? CallId);

public sealed record PbxStartInboundTrackingCommand(
    Guid InteractionId,
    long RecordId,
    int OperatorId,
    string Extension,
    string Phone,
    int? CaseId);

public sealed record PbxSetTrackedCallCaseCommand(long RecordId, int CaseId);

public sealed record PbxSetQueueStatusCommand(string Extension, bool LoggedIn);

public sealed record PbxSetQueueStatusResult(bool Updated);

public sealed record PbxQueueAgentSelection(string Number, string? SkillGroup = null);

public sealed record PbxReplaceQueueAgentsCommand(
    string Number,
    IReadOnlyList<PbxQueueAgentSelection> Agents);

// --- Core -> edge query payloads -------------------------------------------

public sealed record PbxGetParticipantQuery(string Dn, int ParticipantId);

public sealed record PbxParticipantSnapshot(
    int? Id,
    long? CallId,
    string? Status,
    string? Did,
    string? CallerId,
    string? CallerName,
    string? Dn,
    string? OriginatedByDn,
    string? PartyDn,
    string? PartyDnType);

public sealed record PbxGetParticipantsQuery(string? Extension, bool All);

public sealed record PbxParticipantsResult(
    JsonElement? ExtensionParticipants,
    JsonElement? AllParticipants);

public sealed record PbxGetActiveCallsQuery;

public sealed record PbxActiveCallsResult(JsonElement? Calls);

public sealed record PbxGetQueueCatalogQuery;

public sealed record PbxQueueAgentDto(string Number, string Name, string SkillGroup);

public sealed record PbxQueueDto(
    string Id,
    string Number,
    string Name,
    IReadOnlyList<PbxQueueAgentDto> Agents);

public sealed record PbxExtensionDto(string Number, string Name);

public sealed record PbxQueueCatalogResult(
    IReadOnlyList<PbxQueueDto> Queues,
    IReadOnlyList<PbxExtensionDto> Extensions);

public sealed record PbxFetchCdrPageQuery(
    DateTime FromUtc,
    DateTime ToUtc,
    int PageSize,
    int MaxPages);

public sealed record PbxCdrPageResult(IReadOnlyList<JsonElement> Rows);
