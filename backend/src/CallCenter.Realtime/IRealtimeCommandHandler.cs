using System.Text.Json;

namespace CallCenter.Realtime;

/// <summary>
/// Result of a client command received on the realtime channel. When
/// <see cref="DirectResponse"/> is set, the transport sends it back to the
/// connection that issued the command (legacy WS command compatibility).
/// </summary>
public sealed record RealtimeCommandResult(object? DirectResponse = null);

public interface IRealtimeCommandHandler
{
    Task<RealtimeCommandResult> HandleAsync(int operatorId, JsonElement message, CancellationToken ct);
}
