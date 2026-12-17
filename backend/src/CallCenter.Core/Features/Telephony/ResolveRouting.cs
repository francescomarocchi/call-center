using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Telephony;

public static class ResolveRouting
{
    public static async Task<IResult> Handle(
        string? phone,
        RoutingResolver resolver,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["phone"] = ["A phone number is required."]
            });
        }

        var resolution = await resolver.ResolveAsync(
            phone,
            ct,
            allowUnassignedCases: true);
        return Results.Ok(new
        {
            reason = resolution.Reason,
            caseId = resolution.Case?.Id,
            externalRef = resolution.Case?.ExternalRef,
            firstName = resolution.Case?.FirstName,
            lastName = resolution.Case?.LastName,
            operatorId = resolution.Operator?.Id,
            operatorName = resolution.Operator?.DisplayName,
            extension = resolution.Operator?.Extension,
            operatorOnline = resolution.Operator?.IsOnline,
            operatorBusy = resolution.Operator?.IsBusy,
            lastCallAtUtc = resolution.Operator?.LastCallAtUtc
        });
    }
}
