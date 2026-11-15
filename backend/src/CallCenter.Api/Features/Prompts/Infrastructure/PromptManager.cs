using System.Collections.Concurrent;
using System.Text.Json;
using CallCenter.Api.Features.Prompts.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Prompts.Infrastructure;

/// <summary>
/// Holds externally triggered questions (normally from the PBX) until an
/// operator answers over /ws. The first valid answer wins; every other
/// workstation is told to close its copy. Ported from the Node implementation.
/// </summary>
public sealed class PromptManager(
    RealtimeConnections realtime,
    IOptions<PromptOptions> options,
    ILogger<PromptManager> logger)
{
    private readonly ConcurrentDictionary<string, PendingPrompt> _pending = new();

    public IReadOnlyList<OperatorPrompt> GetPending(int? operatorId = null) =>
        _pending.Values
            .Where(x => operatorId is null
                || x.TargetOperatorId is null
                || x.TargetOperatorId == operatorId)
            .OrderBy(x => x.Prompt.CreatedAt)
            .Select(x => x.Prompt)
            .ToArray();

    public async Task<(OperatorPrompt Prompt, Task<PromptResolution> Result)> RequestAsync(
        PromptInput input,
        int? targetOperatorId,
        CancellationToken ct)
    {
        var settings = options.Value;
        var now = DateTime.UtcNow;
        var timeoutMs = Math.Min(
            input.TimeoutMs is > 0 ? input.TimeoutMs.Value : settings.DefaultTimeoutMs,
            settings.MaxTimeoutMs);

        var prompt = new OperatorPrompt(
            $"prompt-{Guid.NewGuid():N}",
            string.IsNullOrWhiteSpace(input.Title) ? "Richiesta operatore" : input.Title.Trim(),
            string.IsNullOrWhiteSpace(input.Question) ? "Richiesta operatore" : input.Question.Trim(),
            input.Options,
            input.AllowCustom,
            now,
            now.AddMilliseconds(timeoutMs),
            input.Meta);

        if (prompt.Options.Count == 0 && !prompt.AllowCustom)
        {
            throw new PromptValidationException(
                "Specifica almeno un'opzione oppure imposta allowCustom.");
        }

        var completion = new TaskCompletionSource<PromptResolution>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var timeoutCts = new CancellationTokenSource();
        var pending = new PendingPrompt(
            prompt,
            now,
            completion,
            timeoutCts,
            targetOperatorId,
            input.AllowDecline);
        _pending[prompt.RequestId] = pending;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(timeoutMs, timeoutCts.Token);
                await SettleAsync(
                    prompt.RequestId,
                    new PromptResolution("timeout", prompt.RequestId, null, DateTime.UtcNow,
                        (long)(DateTime.UtcNow - now).TotalMilliseconds, null));
            }
            catch (OperationCanceledException)
            {
                // Answered/cancelled before the timeout.
            }
        }, CancellationToken.None);

        // Send the popup even if the PBX disconnects a moment later; the
        // cancellation callback on the HTTP request closes it if needed.
        if (targetOperatorId is int operatorId)
        {
            await realtime.SendToOperatorAsync(
                operatorId,
                new { type = "operator-prompt", prompt },
                CancellationToken.None);
        }
        else
        {
            await realtime.BroadcastAsync(
                new { type = "operator-prompt", prompt },
                CancellationToken.None);
        }
        logger.LogInformation(
            "Prompt {RequestId} broadcast with {Count} options.",
            prompt.RequestId,
            prompt.Options.Count);

        return (prompt, completion.Task);
    }

    public async Task<(bool Ok, string? Answer, string? Error)> AnswerAsync(
        string requestId,
        string? value,
        int? caseId = null)
    {
        if (!_pending.TryGetValue(requestId, out var entry))
        {
            return (false, null, "Richiesta non trovata o già chiusa.");
        }

        var answer = value?.Trim();
        if (string.IsNullOrWhiteSpace(answer))
        {
            return (false, null, "Risposta mancante.");
        }

        if (answer == "__decline__")
        {
            if (!entry.AllowDecline)
            {
                return (false, null, "Rifiuto non consentito per questa richiesta.");
            }

            await SettleAsync(
                requestId,
                new PromptResolution(
                    "declined",
                    requestId,
                    null,
                    DateTime.UtcNow,
                    (long)(DateTime.UtcNow - entry.StartedAt).TotalMilliseconds,
                    "operator-declined"));
            return (true, null, null);
        }

        var allowed = entry.Prompt.Options.Any(x => x.Value == answer);
        if (!allowed && !entry.Prompt.AllowCustom)
        {
            return (false, null,
                $"Risposta non valida. Valori ammessi: {string.Join(", ", entry.Prompt.Options.Select(x => x.Value))}.");
        }

        var resolution = new PromptResolution(
            "answered",
            requestId,
            answer,
            DateTime.UtcNow,
            (long)(DateTime.UtcNow - entry.StartedAt).TotalMilliseconds,
            null,
            caseId);

        var settled = await SettleAsync(requestId, resolution);
        return settled ? (true, answer, null) : (false, null, "Richiesta non più attiva.");
    }

    public Task<bool> CancelAsync(string requestId, string reason = "cancelled")
    {
        if (!_pending.TryGetValue(requestId, out var entry))
        {
            return Task.FromResult(false);
        }

        return SettleAsync(
            requestId,
            new PromptResolution(
                "cancelled",
                requestId,
                null,
                DateTime.UtcNow,
                (long)(DateTime.UtcNow - entry.StartedAt).TotalMilliseconds,
                reason));
    }

    private async Task<bool> SettleAsync(string requestId, PromptResolution resolution)
    {
        if (!_pending.TryRemove(requestId, out var entry))
        {
            return false;
        }

        entry.TimeoutCts.Cancel();

        try
        {
            await realtime.BroadcastAsync(
                new
                {
                    type = "operator-prompt-closed",
                    requestId,
                    reason = resolution.Status,
                    answer = resolution.Answer,
                    caseId = resolution.CaseId,
                    at = resolution.At
                },
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not broadcast prompt closure.");
        }

        entry.Completion.TrySetResult(resolution);
        return true;
    }

    public static IReadOnlyList<PromptOption> NormalizeOptions(JsonElement? raw, int maxOptions)
    {
        if (raw is not { ValueKind: JsonValueKind.Array } array)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<PromptOption>();

        foreach (var item in array.EnumerateArray())
        {
            PromptOption? parsed = null;
            if (item.ValueKind == JsonValueKind.String)
            {
                var value = item.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    parsed = new PromptOption(value, value);
                }
            }
            else if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("value", out var valueElement)
                && valueElement.ValueKind == JsonValueKind.String)
            {
                var value = valueElement.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    var label = item.TryGetProperty("label", out var labelElement)
                        && labelElement.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(labelElement.GetString())
                            ? labelElement.GetString()!.Trim()
                            : value;
                    parsed = new PromptOption(value, label);
                }
            }

            if (parsed is null || !seen.Add(parsed.Value))
            {
                continue;
            }

            result.Add(parsed);
            if (result.Count >= maxOptions)
            {
                break;
            }
        }

        return result;
    }

    private sealed record PendingPrompt(
        OperatorPrompt Prompt,
        DateTime StartedAt,
        TaskCompletionSource<PromptResolution> Completion,
        CancellationTokenSource TimeoutCts,
        int? TargetOperatorId,
        bool AllowDecline);
}
