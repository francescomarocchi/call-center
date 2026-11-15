using CallCenter.Api.Infrastructure.Callflow;

namespace CallCenter.Api.Features.Callflow;

public static class CallflowEndpoints
{
    public static async Task<IResult> Register(
        CallflowRegisterRequest request,
        HttpContext context,
        CallflowService service,
        CancellationToken ct)
    {
        if (!service.IsAuthorized(context))
        {
            return Results.Unauthorized();
        }

        try
        {
            var session = await service.RegisterAsync(request, ct);
            return Results.Ok(new
            {
                interactionId = session.Id,
                pollAfterMs = 0
            });
        }
        catch (CallflowValidationException ex)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["request"] = [ex.Message]
            });
        }
    }

    public static async Task<IResult> Decision(
        Guid interactionId,
        HttpContext context,
        CallflowService service,
        CancellationToken ct)
    {
        if (!service.IsAuthorized(context))
        {
            return Results.Unauthorized();
        }

        var session = await service.FindAsync(interactionId, ct);
        return session is null
            ? Results.NotFound()
            : Results.Ok(service.BuildDecision(session));
    }

    public static async Task<IResult> Events(
        Guid interactionId,
        CallflowEventRequest request,
        HttpContext context,
        CallflowService service,
        CancellationToken ct)
    {
        if (!service.IsAuthorized(context))
        {
            return Results.Unauthorized();
        }

        var found = await service.ReportEventAsync(interactionId, request, ct);
        return found ? Results.Ok(new { ok = true }) : Results.NotFound();
    }

    public static async Task<IResult> End(
        Guid interactionId,
        CallflowEndRequest request,
        HttpContext context,
        CallflowService service,
        CancellationToken ct)
    {
        if (!service.IsAuthorized(context))
        {
            return Results.Unauthorized();
        }

        var found = await service.EndAsync(interactionId, request, ct);
        return found ? Results.Ok(new { ok = true }) : Results.NotFound();
    }
}
