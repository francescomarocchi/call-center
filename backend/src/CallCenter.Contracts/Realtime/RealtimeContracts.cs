namespace CallCenter.Contracts.Realtime;

/// <summary>
/// Operator channel message names. Kept as string constants so the local
/// WebSocket adapter and the future managed notification adapter stay
/// wire-compatible with the React store.
/// </summary>
public static class RealtimeMessageTypes
{
    public const string Hello = "hello";
    public const string Me = "me";
    public const string TelephonyStatus = "telephony-status";
    public const string IncomingCall = "incoming-call";
    public const string CallWaiting = "call-waiting";
    public const string CallWaitingClosed = "call-waiting-closed";
    public const string OutboundCall = "outbound-call";
    public const string CallState = "call-state";
    public const string CallEnded = "call-ended";
    public const string CallDismissed = "call-dismissed";
    public const string CallCaseLinked = "call-case-linked";
    public const string RoutingAlert = "routing-alert";
    public const string OperatorPrompt = "operator-prompt";
    public const string OperatorPromptClosed = "operator-prompt-closed";
    public const string OperatorPromptResult = "operator-prompt-result";

    public const string Ping = "ping";
    public const string Pong = "pong";
    public const string DismissCall = "dismiss-call";
    public const string DismissCallWaiting = "dismiss-call-waiting";
    public const string OperatorPromptAnswer = "operator-prompt-answer";
}

/// <summary>
/// Transport-neutral envelope for an operator-facing realtime notification.
/// The local adapter forwards the payload directly to the current socket
/// protocol; a managed notification service can publish the same envelope on
/// a per-operator channel.
/// </summary>
public sealed record RealtimeEventEnvelope(
    string Type,
    int Version,
    DateTime OccurredAtUtc,
    int? OperatorId = null,
    string? CorrelationId = null,
    object? Payload = null);
