using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CallCenter.Contracts;
using CallCenter.Contracts.Realtime;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CallCenter.Realtime;

/// <summary>
/// Authenticated operator WebSocket at /ws. This is the local transport
/// adapter: it checks origin/auth, resolves the operator session and initial
/// snapshot through <see cref="IRealtimeSessionSource"/>, and forwards client
/// commands to <see cref="IRealtimeCommandHandler"/>.
/// </summary>
public sealed class RealtimeHub(
    RealtimeConnections connections,
    IConfiguration configuration,
    ILogger<RealtimeHub> logger)
{
    public async Task HandleAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var origin = context.Request.Headers.Origin.FirstOrDefault();
        var allowedOrigins = configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
        if (!string.IsNullOrWhiteSpace(origin)
            && !allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var ct = context.RequestAborted;
        var sessionSource = context.RequestServices.GetRequiredService<IRealtimeSessionSource>();
        var session = await sessionSource.ResolveAsync(context, ct);
        if (session is null)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var commandHandler = context.RequestServices.GetRequiredService<IRealtimeCommandHandler>();
        var presence = context.RequestServices.GetRequiredService<IOperatorPresence>();

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var connectionId = connections.Add(session.OperatorId, socket);
        var presenceConnectionId = connectionId.ToString("N");
        logger.LogInformation(
            "Realtime connected: operator {OperatorId} ({Name}).",
            session.OperatorId,
            session.OperatorName);

        try
        {
            try
            {
                await presence.OnlineAsync(session.OperatorId, presenceConnectionId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Could not mark operator presence online.");
            }

            foreach (var message in session.InitialMessages)
            {
                await connections.SendToConnectionAsync(connectionId, message, ct);
            }

            await PumpAsync(
                socket,
                session.OperatorId,
                connectionId,
                presence,
                presenceConnectionId,
                commandHandler,
                ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (WebSocketException)
        {
            // Abrupt disconnect from the browser.
        }
        finally
        {
            try
            {
                await presence.OfflineAsync(
                    session.OperatorId,
                    presenceConnectionId,
                    CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Could not clear operator presence.");
            }

            connections.Remove(connectionId);
            logger.LogInformation("Realtime disconnected: operator {OperatorId}.", session.OperatorId);
        }
    }

    private async Task PumpAsync(
        WebSocket socket,
        int operatorId,
        Guid connectionId,
        IOperatorPresence presence,
        string presenceConnectionId,
        IRealtimeCommandHandler commandHandler,
        CancellationToken ct)
    {
        var buffer = new byte[AppLimits.RealtimeBufferBytes];

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                break;
            }

            var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                continue;
            }

            using (document)
            {
                var root = document.RootElement;
                var type = root.TryGetProperty("type", out var typeElement)
                    && typeElement.ValueKind == JsonValueKind.String
                        ? typeElement.GetString()
                        : null;

                if (type == RealtimeMessageTypes.Ping)
                {
                    try
                    {
                        await presence.HeartbeatAsync(operatorId, presenceConnectionId, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogDebug(ex, "Could not refresh operator presence heartbeat.");
                    }

                    await connections.SendToConnectionAsync(connectionId, new { type = RealtimeMessageTypes.Pong }, ct);
                    continue;
                }

                if (type is null)
                {
                    continue;
                }

                var outcome = await commandHandler.HandleAsync(operatorId, root, ct);
                if (outcome.DirectResponse is not null)
                {
                    await connections.SendToConnectionAsync(connectionId, outcome.DirectResponse, ct);
                }
            }
        }
    }
}
