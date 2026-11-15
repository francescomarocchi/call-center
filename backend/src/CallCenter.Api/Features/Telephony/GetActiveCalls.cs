using CallCenter.Api.Features.Telephony.Infrastructure;

namespace CallCenter.Api.Features.Telephony;

public static class GetActiveCalls
{
    public static async Task<IResult> Handle(
        ActiveCallsService activeCalls,
        CancellationToken ct)
    {
        var calls = await activeCalls.GetActiveCallsAsync(ct);
        return calls is null
            ? Results.Problem(
                title: "XAPI ActiveCalls unavailable",
                detail: "Check the service principal's XAPI permissions.",
                statusCode: StatusCodes.Status502BadGateway)
            : Results.Ok(calls);
    }
}
