using CallCenter.Core.Features.Calls.Infrastructure.Cdr;
using CallCenter.Core.Features.Prompts;
using CallCenter.Core.Features.Prompts.Infrastructure;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Features.Calls;

/// <summary>
/// Scheduled CDR ingest entrypoint: lets an external scheduler (EventBridge/
/// Lambda in serverless deployments) trigger one pass without a hosted loop.
/// </summary>
public static class RunCdrIngestion
{
    public static async Task<IResult> Handle(
        HttpContext context,
        CdrIngestionService cdr,
        IOptions<PromptOptions> promptOptions,
        CancellationToken ct)
    {
        if (!PostPrompt.IsAuthorized(context, promptOptions.Value))
        {
            return Results.Json(
                new { ok = false, error = "Token della richiesta non valido." },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var touched = await cdr.RunOnceAsync(ct);
        return Results.Ok(new { ok = true, touchedCalls = touched });
    }
}
