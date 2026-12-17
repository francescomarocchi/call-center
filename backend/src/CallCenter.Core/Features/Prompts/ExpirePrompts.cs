using CallCenter.Core.Features.Prompts.Infrastructure;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Features.Prompts;

/// <summary>
/// Scheduled expiry endpoint: closes overdue prompts stored in the shared
/// state store. Intended for EventBridge Scheduler/CloudWatch in serverless
/// deployments (the local host also runs an in-process sweep).
/// </summary>
public static class ExpirePrompts
{
    public static async Task<IResult> Handle(
        HttpContext context,
        PromptManager prompts,
        IOptions<PromptOptions> options,
        CancellationToken ct)
    {
        if (!PostPrompt.IsAuthorized(context, options.Value))
        {
            return Results.Json(
                new { ok = false, error = "Token della richiesta non valido." },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var expired = await prompts.ExpireOverdueAsync(ct);
        return Results.Ok(new { ok = true, expired });
    }
}
