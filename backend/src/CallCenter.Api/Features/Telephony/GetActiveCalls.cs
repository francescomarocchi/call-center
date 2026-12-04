using CallCenter.Api.Features.Telephony.Infrastructure;

namespace CallCenter.Api.Features.Telephony;

/// <summary>
/// Diagnostic endpoint: serves the shared snapshot when it is fresh, otherwise
/// performs a one-off direct XAPI read.
/// </summary>
public static class GetActiveCalls
{
    public static async Task<IResult> Handle(
        ActiveCallsMonitor monitor,
        ActiveCallsService activeCalls,
        CancellationToken ct)
    {
        if (monitor.TryGetFresh(out var cached) && cached is { } value)
        {
            return Results.Ok(value);
        }

        var calls = await activeCalls.GetActiveCallsAsync(ct);
        return calls is null
            ? Results.Problem(
                title: "XAPI ActiveCalls unavailable",
                detail: "Check the service principal's XAPI permissions.",
                statusCode: StatusCodes.Status502BadGateway)
            : Results.Ok(calls);
    }
}
