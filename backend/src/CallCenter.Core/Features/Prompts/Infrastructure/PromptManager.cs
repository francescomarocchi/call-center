using System.Text.Json;
using CallCenter.Contracts;
using CallCenter.Contracts.Serialization;
using CallCenter.Core.Features.Prompts.Domain;
using CallCenter.Realtime;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Features.Prompts.Infrastructure;

public sealed record PromptCompletionContext(
    OperatorPrompt Prompt,
    int? TargetOperatorId,
    PromptResolution Resolution);

/// <summary>
/// Side effect executed when a prompt is answered (for example linking the
/// operator's selected case to a live call). Runs on whichever instance handles
/// the answer, so it must not rely on instance-local waiters.
/// </summary>
public interface IPromptCompletionHandler
{
    bool CanHandle(OperatorPrompt prompt);

    Task CompleteAsync(PromptCompletionContext context, CancellationToken ct);
}

/// <summary>
/// Holds externally triggered questions (normally from the PBX) until an
/// operator answers. Pending prompts live in the shared state store; expiry is
/// handled by <see cref="ExpireOverdueAsync"/> (in-process sweep or scheduled
/// endpoint), and answer side effects run through completion handlers.
/// </summary>
public sealed class PromptManager(
    ISharedStateStore store,
    IRealtimePublisher realtime,
    IEnumerable<IPromptCompletionHandler> completionHandlers,
    IOptions<PromptOptions> options,
    ILogger<PromptManager> logger)
{
    private const string Prefix = "prompt:";
    private static readonly TimeSpan RetentionGrace = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var serializerOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        serializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
        return serializerOptions;
    }

    public async Task<IReadOnlyList<OperatorPrompt>> GetPendingAsync(
        int? operatorId = null,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var result = new List<OperatorPrompt>();
        foreach (var entry in await store.ListAsync(Prefix, ct))
        {
            var stored = Deserialize(entry.Value);
            if (stored is null || stored.Prompt.ExpiresAt <= now)
            {
                continue;
            }

            if (operatorId is null
                || stored.TargetOperatorId is null
                || stored.TargetOperatorId == operatorId)
            {
                result.Add(stored.Prompt);
            }
        }

        return result.OrderBy(x => x.CreatedAt).ToArray();
    }

    public async Task<OperatorPrompt> RequestAsync(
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

        var stored = new StoredPrompt(prompt, targetOperatorId, input.AllowDecline);
        await store.SetAsync(
            Key(prompt.RequestId),
            JsonSerializer.Serialize(stored, JsonOptions),
            TimeSpan.FromMilliseconds(timeoutMs) + RetentionGrace,
            CancellationToken.None);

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

        return prompt;
    }

    public async Task<(bool Ok, string? Answer, string? Error)> AnswerAsync(
        string requestId,
        string? value,
        int? caseId = null)
    {
        var key = Key(requestId);
        var raw = await store.GetAsync(key, CancellationToken.None);
        var stored = raw is null ? null : Deserialize(raw);
        if (stored is null)
        {
            return (false, null, "Richiesta non trovata o già chiusa.");
        }

        if (stored.Prompt.ExpiresAt <= DateTime.UtcNow)
        {
            await ExpireStoredAsync(key, requestId);
            return (false, null, "Richiesta non trovata o già chiusa.");
        }

        var answer = value?.Trim();
        if (string.IsNullOrWhiteSpace(answer))
        {
            return (false, null, "Risposta mancante.");
        }

        if (answer == "__decline__")
        {
            if (!stored.AllowDecline)
            {
                return (false, null, "Rifiuto non consentito per questa richiesta.");
            }

            var declined = await SettleAsync(
                requestId,
                new PromptResolution(
                    "declined",
                    requestId,
                    null,
                    DateTime.UtcNow,
                    LatencyMs(stored.Prompt),
                    "operator-declined"));
            return declined ? (true, null, null) : (false, null, "Richiesta non più attiva.");
        }

        var allowed = stored.Prompt.Options.Any(x => x.Value == answer);
        if (!allowed && !stored.Prompt.AllowCustom)
        {
            return (false, null,
                $"Risposta non valida. Valori ammessi: {string.Join(", ", stored.Prompt.Options.Select(x => x.Value))}.");
        }

        var resolution = new PromptResolution(
            "answered",
            requestId,
            answer,
            DateTime.UtcNow,
            LatencyMs(stored.Prompt),
            null,
            caseId);

        var settled = await SettleAsync(requestId, resolution);
        if (!settled)
        {
            return (false, null, "Richiesta non più attiva.");
        }

        await InvokeCompletionHandlersAsync(
            new PromptCompletionContext(stored.Prompt, stored.TargetOperatorId, resolution));
        return (true, answer, null);
    }

    public async Task<bool> CancelAsync(string requestId, string reason = "cancelled")
    {
        var raw = await store.GetAsync(Key(requestId), CancellationToken.None);
        var stored = raw is null ? null : Deserialize(raw);
        if (stored is null)
        {
            return false;
        }

        return await SettleAsync(
            requestId,
            new PromptResolution(
                "cancelled",
                requestId,
                null,
                DateTime.UtcNow,
                LatencyMs(stored.Prompt),
                reason));
    }

    /// <summary>
    /// Closes prompts whose timeout elapsed. Safe to run on several instances
    /// at once: removal from the shared store is atomic, so only one instance
    /// broadcasts and runs completion work for a given prompt.
    /// </summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var expired = 0;
        foreach (var entry in await store.ListAsync(Prefix, ct))
        {
            var stored = Deserialize(entry.Value);
            if (stored is null || stored.Prompt.ExpiresAt > now)
            {
                continue;
            }

            var removed = await store.TryRemoveAsync(entry.Key, ct);
            if (!removed)
            {
                continue;
            }

            expired++;
            await BroadcastClosedAsync(
                stored.Prompt.RequestId,
                new PromptResolution(
                    "timeout",
                    stored.Prompt.RequestId,
                    null,
                    now,
                    LatencyMs(stored.Prompt),
                    null));
            logger.LogInformation(
                "Prompt {RequestId} expired after timeout.",
                stored.Prompt.RequestId);
        }

        return expired;
    }

    private async Task ExpireStoredAsync(string key, string requestId)
    {
        var removed = await store.TryRemoveAsync(key, CancellationToken.None);
        if (!removed)
        {
            return;
        }

        await BroadcastClosedAsync(
            requestId,
            new PromptResolution(
                "timeout",
                requestId,
                null,
                DateTime.UtcNow,
                0,
                null));
    }

    private async Task<bool> SettleAsync(string requestId, PromptResolution resolution)
    {
        var removed = await store.TryRemoveAsync(Key(requestId), CancellationToken.None);
        if (!removed)
        {
            return false;
        }

        await BroadcastClosedAsync(requestId, resolution);
        return true;
    }

    private async Task BroadcastClosedAsync(string requestId, PromptResolution resolution)
    {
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
    }

    private async Task InvokeCompletionHandlersAsync(PromptCompletionContext context)
    {
        foreach (var handler in completionHandlers)
        {
            if (!handler.CanHandle(context.Prompt))
            {
                continue;
            }

            try
            {
                await handler.CompleteAsync(context, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Prompt completion handler failed for {RequestId}.",
                    context.Prompt.RequestId);
            }
        }
    }

    private static long LatencyMs(OperatorPrompt prompt) =>
        (long)(DateTime.UtcNow - prompt.CreatedAt).TotalMilliseconds;

    private static string Key(string requestId) => $"{Prefix}{requestId}";

    private static StoredPrompt? Deserialize(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<StoredPrompt>(value, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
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

    private sealed record StoredPrompt(
        OperatorPrompt Prompt,
        int? TargetOperatorId,
        bool AllowDecline);
}
