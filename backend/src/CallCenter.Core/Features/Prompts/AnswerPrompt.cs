using CallCenter.Core.Features.Prompts.Infrastructure;

namespace CallCenter.Core.Features.Prompts;

public sealed record AnswerPromptRequest(string? Value, int? CaseId);

public sealed record AnswerPromptResponse(
    string RequestId,
    bool Ok,
    string? Answer,
    string? Error);

/// <summary>
/// REST answer for an operator prompt. Replaces the former WebSocket
/// operator-prompt-answer command; PromptManager still broadcasts prompt
/// closure to every connected workstation.
/// </summary>
public static class AnswerPrompt
{
    public static async Task<IResult> Handle(
        string requestId,
        AnswerPromptRequest request,
        PromptManager prompts,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(requestId))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["requestId"] = ["requestId is required."]
            });
        }

        var outcome = await prompts.AnswerAsync(requestId, request.Value, request.CaseId);
        return Results.Ok(new AnswerPromptResponse(
            requestId,
            outcome.Ok,
            outcome.Answer,
            outcome.Error));
    }
}
