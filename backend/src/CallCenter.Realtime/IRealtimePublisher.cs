namespace CallCenter.Realtime;

/// <summary>
/// Port for operator-facing realtime notifications. Business and PBX services
/// depend on this abstraction; the local in-process WebSocket adapter
/// (<see cref="RealtimeConnections"/>) implements it today, and a managed AWS
/// notification adapter can replace it without touching call logic.
/// </summary>
public interface IRealtimePublisher
{
    Task SendToOperatorAsync(int operatorId, object payload, CancellationToken ct);

    Task BroadcastAsync(object payload, CancellationToken ct);
}
