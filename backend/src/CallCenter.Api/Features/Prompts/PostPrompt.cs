using System.Text.Json;
using CallCenter.Api.Infrastructure.Persistence;
using CallCenter.Api.Infrastructure.Prompts;
using CallCenter.Api.Infrastructure.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Prompts;

public sealed record PromptRequestDto(
    string? Title,
    string? Question,
    JsonElement? Options,
    bool? AllowCustom,
    int? TimeoutMs,
    JsonElement? Meta);

/// <summary>
/// POST /api/prompts — the endpoint the PBX Call Script already calls.
/// The HTTP request stays open until an operator answers on /ws, or until the
/// timeout/disconnect. Same payload and response shapes as the Node BFF.
/// </summary>
public static class PostPrompt
{
    public static async Task<IResult> Handle(
        PromptRequestDto request,
        HttpContext context,
        PromptManager prompts,
        RealtimeConnections realtime,
        CallCenterDbContext db,
        IOptions<PromptOptions> options,
        CancellationToken ct)
    {
        if (!IsAuthorized(context, options.Value))
        {
            return Results.Json(
                new { ok = false, error = "Token della richiesta non valido." },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (realtime.Count == 0)
        {
            return Results.Json(
                new
                {
                    ok = false,
                    error = "Nessuna postazione operatore connessa al WebSocket."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        IReadOnlyList<PromptOption> promptOptions;
        if (request.Options is { ValueKind: JsonValueKind.Array } rawOptions)
        {
            promptOptions = PromptManager.NormalizeOptions(rawOptions, options.Value.MaxOptions);
        }
        else
        {
            // Same idea as the old "discovered PBX internals" default: offer the
            // current extensions of active operators.
            var rows = await db.Operators
                .AsNoTracking()
                .Where(o => o.IsActive && o.Extensions.Any(e => e.ValidToUtc == null))
                .Select(o => new
                {
                    o.DisplayName,
                    Extension = o.Extensions
                        .Where(e => e.ValidToUtc == null)
                        .OrderByDescending(e => e.ValidFromUtc)
                        .Select(e => e.Extension)
                        .FirstOrDefault()
                })
                .ToListAsync(ct);

            promptOptions = rows
                .Where(x => !string.IsNullOrWhiteSpace(x.Extension))
                .Select(x => new PromptOption(x.Extension!, $"{x.Extension} · {x.DisplayName}"))
                .DistinctBy(x => x.Value)
                .ToArray();
        }

        if (promptOptions.Count == 0 && request.AllowCustom != true)
        {
            return Results.Json(
                new
                {
                    ok = false,
                    error = "Specifica almeno un'opzione oppure imposta allowCustom."
                },
                statusCode: StatusCodes.Status400BadRequest);
        }

        OperatorPrompt prompt;
        Task<PromptResolution> result;
        try
        {
            (prompt, result) = await prompts.RequestAsync(
                new PromptInput(
                    request.Title,
                    request.Question,
                    promptOptions,
                    request.AllowCustom == true,
                    request.TimeoutMs,
                    request.Meta),
                ct);
        }
        catch (PromptValidationException ex)
        {
            return Results.Json(
                new { ok = false, error = ex.Message },
                statusCode: StatusCodes.Status400BadRequest);
        }

        using var registration = ct.Register(() =>
        {
            _ = prompts.CancelAsync(prompt.RequestId, "caller-disconnected");
        });

        var resolution = await result;

        return resolution.Status switch
        {
            "answered" => Results.Json(new
            {
                ok = true,
                requestId = resolution.RequestId,
                answer = resolution.Answer,
                status = resolution.Status,
                at = resolution.At,
                latencyMs = resolution.LatencyMs
            }),
            "timeout" => Results.Json(
                new
                {
                    ok = false,
                    requestId = resolution.RequestId,
                    status = resolution.Status,
                    error = "Nessuna risposta dall'operatore entro il tempo previsto."
                },
                statusCode: StatusCodes.Status408RequestTimeout),
            _ => Results.Json(
                new
                {
                    ok = false,
                    requestId = resolution.RequestId,
                    status = resolution.Status,
                    reason = resolution.Reason,
                    error = "Richiesta annullata dal server."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable)
        };
    }

    private static bool IsAuthorized(HttpContext context, PromptOptions options)
    {
        var expected = options.ApiToken;
        if (string.IsNullOrWhiteSpace(expected))
        {
            return true;
        }

        var direct = context.Request.Headers["X-Api-Token"].FirstOrDefault()?.Trim();
        if (string.Equals(direct, expected, StringComparison.Ordinal))
        {
            return true;
        }

        var authorization = context.Request.Headers.Authorization.FirstOrDefault()?.Trim() ?? string.Empty;
        return authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            && string.Equals(authorization[7..].Trim(), expected, StringComparison.Ordinal);
    }
}
