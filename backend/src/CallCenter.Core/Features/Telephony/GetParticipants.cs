using System.Text.Json;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Telephony;

/// <summary>Diagnostic: show exactly what 3CX exposes for an extension.</summary>
public static class GetParticipants
{
    public static async Task<IResult> Handle(
        string? extension,
        bool? all,
        IPbxEdgeGateway edge,
        CancellationToken ct
    )
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]> { ["extension"] = ["extension is required."] }
            );
        }

        try
        {
            var result = await edge.GetParticipantsAsync(
                new PbxGetParticipantsQuery(extension, all == true),
                ct
            );

            JsonElement? filtered = result.ExtensionParticipants;
            JsonElement? everything = result.AllParticipants;

            return Results.Ok(
                new
                {
                    extension,
                    participants = filtered,
                    all = everything,
                }
            );
        }
        catch (Exception ex)
        {
            return Results.Problem(
                title: "Telephony query failed",
                detail: ex.Message,
                statusCode: StatusCodes.Status502BadGateway
            );
        }
    }
}
