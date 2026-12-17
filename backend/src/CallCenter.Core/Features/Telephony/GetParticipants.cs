using System.Text.Json;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Telephony;

/// <summary>Diagnostic: show exactly what 3CX exposes for an extension.</summary>
public static class GetParticipants
{
    public static async Task<IResult> Handle(
        string? extension,
        bool? all,
        ITelephonyGateway gateway,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["extension"] = ["extension is required."]
            });
        }

        try
        {
            var filtered = await gateway.RequestAsync(
                $"/callcontrol/{extension}/participants",
                null,
                ct);

            JsonElement? everything = null;
            if (all == true)
            {
                everything = await gateway.RequestAsync("/callcontrol", null, ct);
            }

            return Results.Ok(new
            {
                extension,
                participants = filtered,
                all = everything
            });
        }
        catch (Exception ex)
        {
            return Results.Problem(
                title: "Telephony query failed",
                detail: ex.Message,
                statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
