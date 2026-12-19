using System.Threading.Channels;
using CallCenter.Contracts.Messaging;
using CallCenter.Contracts.Pbx;
using Microsoft.Extensions.Options;

namespace CallCenter.PbxEdge;

/// <summary>
/// Owns the single active Call Control connection: token, socket, reconnect
/// and the event queue. 3CX invalidates older tokens for the same client, so
/// there must be exactly one instance of this service. Events leave the edge
/// through <see cref="IPbxEventPublisher"/>.
/// </summary>
public sealed class ThreeCxConnector(
    TelephonyGateway gateway,
    ThreeCxTokenProvider tokens,
    IPbxEventPublisher events,
    ActiveCallsMonitor activeCalls,
    IOptions<TelephonyOptions> options,
    ILogger<ThreeCxConnector> logger) : BackgroundService
{
    private readonly Channel<ParticipantEvent> _events = Channel.CreateUnbounded<ParticipantEvent>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var telephony = options.Value;

        if (!telephony.IsConfigured)
        {
            var message = telephony.Enabled
                ? "Telephony is enabled but Host/ClientId/ClientSecret are incomplete."
                : "Telephony is disabled.";
            logger.LogWarning("{Message}", message);
            gateway.SetStatus(connected: false, message);
            await NotifyStatusAsync(stoppingToken);
            return;
        }

        var processor = Task.Run(() => ProcessEventsAsync(stoppingToken), stoppingToken);
        var attempt = 0;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var connection = await CallControlConnection.OpenAsync(tokens, telephony, stoppingToken);
                    gateway.Attach(connection);
                    gateway.SetStatus(connected: true, lastError: null);
                    logger.LogInformation(
                        "3CX Call Control connected on {Host} (AppDn {AppDn}, incoming DID {Did}).",
                        telephony.NormalizedHost,
                        telephony.ResolvedAppDn,
                        telephony.NormalizedDid);
                    await NotifyStatusAsync(stoppingToken);
                    attempt = 0;

                    await connection.RunAsync(
                        participantEvent =>
                        {
                            _events.Writer.TryWrite(participantEvent);
                            // State lives in XAPI, not in the event. Refresh the
                            // shared snapshot now instead of waiting for the tick.
                            activeCalls.TriggerRefresh();
                            return ValueTask.CompletedTask;
                        },
                        stoppingToken);

                    if (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }

                    throw new ThreeCxException("3CX WebSocket closed.");
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    gateway.Attach(null);
                    gateway.SetStatus(connected: false, ex.Message);
                    logger.LogWarning(ex, "3CX connection failed or was lost.");

                    try
                    {
                        await NotifyStatusAsync(stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    var delay = TimeSpan.FromSeconds(Math.Min(
                        telephony.ReconnectMaxDelaySeconds,
                        Math.Pow(2, Math.Min(attempt, telephony.ReconnectMaxExponent))));
                    attempt++;
                    logger.LogInformation("Reconnecting to 3CX in {Delay}s.", delay.TotalSeconds);

                    try
                    {
                        await Task.Delay(delay, stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            gateway.Attach(null);
            _events.Writer.TryComplete();
            await processor;
        }
    }

    private async Task ProcessEventsAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var participantEvent in _events.Reader.ReadAllAsync(ct))
            {
                try
                {
                    var type = participantEvent.Upserted
                        ? PbxEventTypes.ParticipantUpserted
                        : PbxEventTypes.ParticipantRemoved;
                    await events.PublishAsync(
                        PbxMessageSerializer.Event(
                            type,
                            new PbxParticipantEventPayload(
                                participantEvent.Dn,
                                participantEvent.ParticipantId,
                                participantEvent.Upserted),
                            participantId: participantEvent.ParticipantId,
                            correlationId: participantEvent.Dn),
                        ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Error while publishing a 3CX participant event.");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task NotifyStatusAsync(CancellationToken ct)
    {
        try
        {
            var status = gateway.Status;
            await events.PublishAsync(
                PbxMessageSerializer.Event(
                    PbxEventTypes.TelephonyStatus,
                    new PbxTelephonyStatusPayload(
                        options.Value.IsConfigured,
                        status.Connected,
                        status.AppDn,
                        status.Extension,
                        status.LastError,
                        status.UpdatedAtUtc)),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not publish telephony status.");
        }
    }
}
