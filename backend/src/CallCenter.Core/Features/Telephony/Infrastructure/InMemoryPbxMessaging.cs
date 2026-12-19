using System.Threading.Channels;
using CallCenter.Contracts.Messaging;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>
/// In-memory replacement for the cloud event/command channel. The PBX edge
/// publishes events into an unbounded channel; a hosted pump delivers them to
/// the core event processor. In production this is replaced by an SQS
/// publisher/consumer without changing edge or core business code.
/// </summary>
public sealed class InMemoryPbxEventBus : IPbxEventPublisher, IPbxEventSubscriber
{
    private readonly Channel<PbxEventEnvelope> _channel = Channel.CreateUnbounded<PbxEventEnvelope>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false }
    );

    public ValueTask PublishAsync(PbxEventEnvelope envelope, CancellationToken ct = default) =>
        _channel.Writer.WriteAsync(envelope, ct);

    public IAsyncEnumerable<PbxEventEnvelope> ReadAllAsync(CancellationToken ct = default) =>
        _channel.Reader.ReadAllAsync(ct);
}

/// <summary>
/// In-memory request/reply transport for core -> edge commands and queries.
/// The SQS implementation will use the same <see cref="IPbxCommandClient"/> /
/// <see cref="IPbxQueryClient"/> contracts.
/// </summary>
public sealed class InMemoryPbxRequestBus(
    IPbxCommandHandler commandHandler,
    IPbxQueryHandler queryHandler
) : IPbxCommandClient, IPbxQueryClient
{
    public Task<PbxResponseEnvelope> SendAsync(
        PbxCommandEnvelope command,
        CancellationToken ct = default
    ) => commandHandler.HandleAsync(command, ct);

    public Task<PbxResponseEnvelope> QueryAsync(
        PbxQueryEnvelope query,
        CancellationToken ct = default
    ) => queryHandler.HandleAsync(query, ct);
}

/// <summary>Local hosted pump equivalent to the Lambda SQS trigger.</summary>
public sealed class PbxCoreEventPump(
    IPbxEventSubscriber subscriber,
    IPbxEventProcessor processor,
    ILogger<PbxCoreEventPump> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var envelope in subscriber.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await processor.HandleAsync(envelope, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "PBX event pump failed for {EventType}.", envelope.Type);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }
}

/// <summary>
/// Composition helper for the local in-memory messaging strategy. A cloud
/// deployment registers an SQS/Lambda transport against the same contracts
/// instead of calling this method.
/// </summary>
public static class PbxMessagingServiceCollectionExtensions
{
    public static IServiceCollection AddInMemoryPbxMessaging(this IServiceCollection services)
    {
        services.AddSingleton<InMemoryPbxEventBus>();
        services.AddSingleton<IPbxEventPublisher>(sp =>
            sp.GetRequiredService<InMemoryPbxEventBus>()
        );
        services.AddSingleton<IPbxEventSubscriber>(sp =>
            sp.GetRequiredService<InMemoryPbxEventBus>()
        );
        services.AddSingleton<InMemoryPbxRequestBus>();
        services.AddSingleton<IPbxCommandClient>(sp =>
            sp.GetRequiredService<InMemoryPbxRequestBus>()
        );
        services.AddSingleton<IPbxQueryClient>(sp =>
            sp.GetRequiredService<InMemoryPbxRequestBus>()
        );
        services.AddSingleton<IPbxEdgeGateway, PbxEdgeGateway>();
        services.AddSingleton<IPbxEventProcessor, CorePbxEventProcessor>();
        services.AddHostedService<PbxCoreEventPump>();
        return services;
    }
}
