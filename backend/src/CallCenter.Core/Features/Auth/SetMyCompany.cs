using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Auth;

public sealed record SetCompanyRequest(string? InsuranceCode);

/// <summary>
/// Switch the operator's active company. The same person can work for more
/// than one company over the day without seeing every company at once.
/// </summary>
public static class SetMyCompany
{
    public static async Task<IResult> Handle(
        SetCompanyRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var code = request.InsuranceCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["insuranceCode"] = ["Insurance code is required."]
            });
        }

        var insurance = await db.Insurances
            .SingleOrDefaultAsync(x => x.Code == code && x.IsActive, ct);
        if (insurance is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["insuranceCode"] = ["Unknown or inactive insurance."]
            });
        }

        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status409Conflict);
        }

        op.InsuranceId = insurance.Id;
        op.Insurance = insurance;
        op.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        return Results.Ok(await MeResponse.CreateAsync(db, op, ct));
    }
}
