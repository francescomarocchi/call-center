using System.Text.Json;
using CallCenter.Contracts.Realtime;
using CallCenter.Core.Features.Prompts.Infrastructure;

namespace CallCenter.Core.Features.Shared.Infrastructure.Realtime;

/// <summary>
/// Compatibility handler for commands that used to arrive over the operator
/// WebSocket. The frontend now uses REST endpoints; this keeps older clients
/// working while the transport remains behind the realtime port.
/// </summary>
public sealed class RealtimeCommandHandler(
    OperatorRealtimeCommands commands,
    PromptManager prompts) : IRealtimeCommandHandler
{
    public async Task<RealtimeCommandResult> HandleAsync(
        int operatorId,
        JsonElement message,
        CancellationToken ct)
    {
        var type = message.TryGetProperty("type", out var typeElement)
            && typeElement.ValueKind == JsonValueKind.String
                ? typeElement.GetString()
                : null;

        switch (type)
        {
            case RealtimeMessageTypes.DismissCall:
            {
                Guid? interactionId = null;
                int? participantId = null;

                if (message.TryGetProperty("interactionId", out var interactionElement)
                    && interactionElement.ValueKind == JsonValueKind.String
                    && Guid.TryParse(interactionElement.GetString(), out var parsedInteraction))
                {
                    interactionId = parsedInteraction;
                }
                else if (message.TryGetProperty("participantId", out var participantElement)
                    && participantElement.ValueKind == JsonValueKind.Number
                    && participantElement.TryGetInt32(out var parsedParticipant))
                {
                    participantId = parsedParticipant;
                }

                await commands.DismissCallAsync(operatorId, interactionId, participantId, ct);
                return new RealtimeCommandResult();
            }

            case RealtimeMessageTypes.DismissCallWaiting:
            {
                var id = message.TryGetProperty("id", out var idElement)
                    && idElement.ValueKind == JsonValueKind.String
                        ? idElement.GetString()
                        : null;

                if (!string.IsNullOrWhiteSpace(id))
                {
                    await commands.DismissCallWaitingAsync(operatorId, id, ct);
                }

                return new RealtimeCommandResult();
            }

            case RealtimeMessageTypes.OperatorPromptAnswer:
            {
                var requestId = message.TryGetProperty("requestId", out var requestElement)
                    && requestElement.ValueKind == JsonValueKind.String
                        ? requestElement.GetString()
                        : null;
                var value = message.TryGetProperty("value", out var valueElement)
                    && valueElement.ValueKind == JsonValueKind.String
                        ? valueElement.GetString()
                        : null;
                var caseId = message.TryGetProperty("caseId", out var caseElement)
                    && caseElement.ValueKind == JsonValueKind.Number
                    && caseElement.TryGetInt32(out var parsedCaseId)
                        ? parsedCaseId
                        : (int?)null;

                if (string.IsNullOrWhiteSpace(requestId))
                {
                    return new RealtimeCommandResult(new
                    {
                        type = RealtimeMessageTypes.OperatorPromptResult,
                        ok = false,
                        error = "requestId mancante."
                    });
                }

                var outcome = await prompts.AnswerAsync(requestId, value, caseId);
                return new RealtimeCommandResult(new
                {
                    type = RealtimeMessageTypes.OperatorPromptResult,
                    requestId,
                    ok = outcome.Ok,
                    answer = outcome.Answer,
                    error = outcome.Error
                });
            }

            default:
                return new RealtimeCommandResult();
        }
    }
}
