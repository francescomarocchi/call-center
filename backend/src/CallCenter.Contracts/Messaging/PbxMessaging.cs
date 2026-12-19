using CallCenter.Contracts.Pbx;

namespace CallCenter.Contracts.Messaging;

/// <summary>
/// Outbound port used by the PBX edge to publish domain events to the core.
/// Local hosts use an in-memory channel; production uses SQS/EventBridge.
/// </summary>
public interface IPbxEventPublisher
{
    ValueTask PublishAsync(PbxEventEnvelope envelope, CancellationToken ct = default);
}

/// <summary>Consumes edge events (local hosted pump or a Lambda SQS trigger).</summary>
public interface IPbxEventSubscriber
{
    IAsyncEnumerable<PbxEventEnvelope> ReadAllAsync(CancellationToken ct = default);
}

/// <summary>Core -> edge command client (local in-memory transport or SQS command queue).</summary>
public interface IPbxCommandClient
{
    Task<PbxResponseEnvelope> SendAsync(PbxCommandEnvelope command, CancellationToken ct = default);
}

/// <summary>Core -> edge query client (local in-memory transport or SQS request/reply).</summary>
public interface IPbxQueryClient
{
    Task<PbxResponseEnvelope> QueryAsync(PbxQueryEnvelope query, CancellationToken ct = default);
}

public interface IPbxEventProcessor
{
    Task HandleAsync(PbxEventEnvelope envelope, CancellationToken ct = default);
}

public interface IPbxCommandHandler
{
    Task<PbxResponseEnvelope> HandleAsync(PbxCommandEnvelope command, CancellationToken ct = default);
}

public interface IPbxQueryHandler
{
    Task<PbxResponseEnvelope> HandleAsync(PbxQueryEnvelope query, CancellationToken ct = default);
}
