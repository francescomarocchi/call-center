using System.Text.Json;

namespace CallCenter.Core.Features.Prompts.Domain;

public sealed record PromptOption(string Value, string Label);

public sealed record OperatorPrompt(
    string RequestId,
    string Title,
    string Question,
    IReadOnlyList<PromptOption> Options,
    bool AllowCustom,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    JsonElement? Meta);

public sealed record PromptResolution(
    string Status,
    string RequestId,
    string? Answer,
    DateTime At,
    long LatencyMs,
    string? Reason,
    int? CaseId = null);

public sealed record PromptInput(
    string? Title,
    string? Question,
    IReadOnlyList<PromptOption> Options,
    bool AllowCustom,
    bool AllowDecline,
    int? TimeoutMs,
    JsonElement? Meta);

public sealed class PromptValidationException(string message) : Exception(message);
