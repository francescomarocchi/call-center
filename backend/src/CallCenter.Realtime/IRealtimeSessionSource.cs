using Microsoft.AspNetCore.Http;

namespace CallCenter.Realtime;

/// <summary>
/// Everything needed to open an operator realtime connection: the resolved
/// operator and the initial messages to replay (hello, telephony status,
/// pending calls/prompts, active outbound call). Implemented by the core so
/// the transport layer does not touch persistence or business state.
/// </summary>
public sealed record RealtimeConnectionSession(
    int OperatorId,
    string OperatorName,
    IReadOnlyList<object> InitialMessages);

public interface IRealtimeSessionSource
{
    Task<RealtimeConnectionSession?> ResolveAsync(HttpContext context, CancellationToken ct);
}
