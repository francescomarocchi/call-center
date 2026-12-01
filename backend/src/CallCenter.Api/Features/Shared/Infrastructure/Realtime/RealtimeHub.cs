using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Auth;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Shared.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Prompts.Infrastructure;
using CallCenter.Api.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Shared.Infrastructure.Realtime;

/// <summary>
/// Authenticated operator WebSocket at /ws. The browser identifies itself
/// with the Cognito token (query access_token for the PoC) or, in dev mode,
/// with the X-Dev-User header / devUser query parameter.
/// </summary>
public sealed class RealtimeHub(
    RealtimeConnections connections,
    IncomingCallRegistry registry,
    CallWaitingRegistry callWaiting,
    PromptManager prompts,
    TelephonyGateway gateway,
    IOptions<TelephonyOptions> telephony,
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

        var user = context.RequestServices.GetRequiredService<ICurrentUser>();
        var db = context.RequestServices.GetRequiredService<CallCenterDbContext>();
        var ct = context.RequestAborted;

        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var connectionId = connections.Add(op.Id, socket);
        logger.LogInformation("Realtime connected: operator {OperatorId} ({Name}).", op.Id, op.DisplayName);

        try
        {
            var me = await MeResponse.CreateAsync(db, op, ct);
            await connections.SendToConnectionAsync(connectionId, new { type = "hello", me }, ct);
            await connections.SendToConnectionAsync(connectionId, StatusMessage(), ct);

            // Calls that arrived while the operator was busy are informational
            // and survive a page reload until dismissed.
            foreach (var waiting in callWaiting.For(op.Id))
            {
                await connections.SendToConnectionAsync(
                    connectionId,
                    new { type = "call-waiting", call = waiting },
                    ct);
            }

            foreach (var call in registry.For(op.Id))
            {
                await connections.SendToConnectionAsync(connectionId, new { type = "incoming-call", call }, ct);
            }

            // A refreshed/reopened workstation must still see unanswered prompts.
            foreach (var prompt in prompts.GetPending(op.Id))
            {
                await connections.SendToConnectionAsync(connectionId, new { type = "operator-prompt", prompt }, ct);
            }

            // Re-send the active outbound call (if any) so a reconnect does not
            // leave a stale card or lose the busy state.
            var activeOutbound = await db.CallRecords
                .AsNoTracking()
                .Where(x => x.OperatorId == op.Id
                    && x.Direction == CallDirection.Outbound
                    && x.Status != CallLifecycle.Ended
                    && x.Status != CallLifecycle.Failed)
                .OrderByDescending(x => x.StartedAtUtc)
                .Select(x => new
                {
                    RecordId = x.Id,
                    x.CaseId,
                    x.Phone,
                    x.Extension,
                    x.Status,
                    x.StartedAtUtc,
                    ExternalRef = x.Case != null ? x.Case.ExternalRef : null,
                    FirstName = x.Case != null ? x.Case.FirstName : null,
                    LastName = x.Case != null ? x.Case.LastName : null
                })
                .FirstOrDefaultAsync(ct);

            if (activeOutbound is not null)
            {
                await connections.SendToConnectionAsync(
                    connectionId,
                    new
                    {
                        type = "outbound-call",
                        call = new
                        {
                            recordId = activeOutbound.RecordId,
                            caseId = activeOutbound.CaseId ?? 0,
                            externalRef = activeOutbound.ExternalRef,
                            firstName = activeOutbound.FirstName,
                            lastName = activeOutbound.LastName,
                            phone = activeOutbound.Phone,
                            extension = activeOutbound.Extension,
                            status = activeOutbound.Status.ToString(),
                            startedAtUtc = activeOutbound.StartedAtUtc
                        }
                    },
                    ct);
            }

            await PumpAsync(socket, op.Id, connectionId, ct);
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
            connections.Remove(connectionId);
            logger.LogInformation("Realtime disconnected: operator {OperatorId}.", op.Id);
        }
    }

    private object StatusMessage()
    {
        var status = gateway.Status;
        return new
        {
            type = "telephony-status",
            status = new
            {
                enabled = status.Enabled && telephony.Value.IsConfigured,
                connected = status.Connected,
                appDn = status.AppDn,
                extension = status.Extension,
                lastError = status.LastError,
                updatedAtUtc = status.UpdatedAtUtc
            }
        };
    }

    private async Task PumpAsync(
        WebSocket socket,
        int operatorId,
        Guid connectionId,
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

                if (type == "ping")
                {
                    await connections.SendToConnectionAsync(connectionId, new { type = "pong" }, ct);
                    continue;
                }

                if (type == "dismiss-call")
                {
                    Guid? interactionId = null;
                    int? participantId = null;

                    if (root.TryGetProperty("interactionId", out var interactionElement)
                        && interactionElement.ValueKind == JsonValueKind.String
                        && Guid.TryParse(interactionElement.GetString(), out var parsedInteraction))
                    {
                        interactionId = parsedInteraction;
                        registry.RemoveByInteraction(parsedInteraction);
                    }
                    else if (root.TryGetProperty("participantId", out var participantElement)
                        && participantElement.ValueKind == JsonValueKind.Number
                        && participantElement.TryGetInt32(out var parsedParticipant))
                    {
                        participantId = parsedParticipant;
                        registry.RemoveByParticipant(parsedParticipant);
                    }

                    if (interactionId is not null || participantId is not null)
                    {
                        await connections.SendToOperatorAsync(
                            operatorId,
                            new
                            {
                                type = "call-dismissed",
                                interactionId,
                                participantId
                            },
                            ct);
                    }

                    continue;
                }

                if (type == "dismiss-call-waiting")
                {
                    var id = root.TryGetProperty("id", out var idElement)
                        && idElement.ValueKind == JsonValueKind.String
                            ? idElement.GetString()
                            : null;

                    if (!string.IsNullOrWhiteSpace(id) && callWaiting.Remove(id, operatorId))
                    {
                        await connections.SendToOperatorAsync(
                            operatorId,
                            new { type = "call-waiting-closed", id },
                            ct);
                    }

                    continue;
                }

                if (type != "operator-prompt-answer")
                {
                    continue;
                }

                var requestId = root.TryGetProperty("requestId", out var requestElement)
                    && requestElement.ValueKind == JsonValueKind.String
                        ? requestElement.GetString()
                        : null;

                var value = root.TryGetProperty("value", out var valueElement)
                    && valueElement.ValueKind == JsonValueKind.String
                        ? valueElement.GetString()
                        : null;

                var caseId = root.TryGetProperty("caseId", out var caseElement)
                    && caseElement.ValueKind == JsonValueKind.Number
                    && caseElement.TryGetInt32(out var parsedCaseId)
                        ? parsedCaseId
                        : (int?)null;

                if (string.IsNullOrWhiteSpace(requestId))
                {
                    await connections.SendToConnectionAsync(
                        connectionId,
                        new
                        {
                            type = "operator-prompt-result",
                            ok = false,
                            error = "requestId mancante."
                        },
                        ct);
                    continue;
                }

                var outcome = await prompts.AnswerAsync(requestId, value, caseId);
                await connections.SendToConnectionAsync(
                    connectionId,
                    new
                    {
                        type = "operator-prompt-result",
                        requestId,
                        ok = outcome.Ok,
                        answer = outcome.Answer,
                        error = outcome.Error
                    },
                    ct);
            }
        }
    }
}
