using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Telephony;

public static class GetTelephonyStatus
{
    public static IResult Handle(ITelephonyStatusSource gateway)
    {
        var status = gateway.Status;
        return Results.Ok(new
        {
            enabled = status.Enabled,
            connected = status.Connected,
            appDn = status.AppDn,
            extension = status.Extension,
            lastError = status.LastError,
            updatedAtUtc = status.UpdatedAtUtc
        });
    }
}
