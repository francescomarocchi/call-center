using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Auth;

public sealed record ActivateRequest(string? InsuranceCode, string? Extension);

public static class ActivateMe
{
    public static async Task<IResult> Handle(
        ActivateRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var insuranceCode = request.InsuranceCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(insuranceCode))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["insuranceCode"] = ["Insurance code is required."]
            });
        }

        if (!ExtensionNumber.IsValid(request.Extension))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["extension"] = ["Extension must be 2-6 digits."]
            });
        }

        var insurance = await db.Insurances
            .SingleOrDefaultAsync(x => x.Code == insuranceCode && x.IsActive, ct);
        if (insurance is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["insuranceCode"] = ["Unknown or inactive insurance."]
            });
        }

        var now = DateTime.UtcNow;
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            op = new Operator
            {
                CognitoSub = user.Sub,
                DisplayName = string.IsNullOrWhiteSpace(user.Name) ? (user.Email ?? "Operator") : user.Name,
                Email = user.Email,
                InsuranceId = insurance.Id,
                Insurance = insurance,
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Operators.Add(op);

            // The extension row needs the generated operator id.
            await db.SaveChangesAsync(ct);
        }
        else
        {
            op.InsuranceId = insurance.Id;
            op.Insurance = insurance;
            op.UpdatedAtUtc = now;
        }

        await CloseCurrentExtensionsAsync(db, op.Id, now, ct);
        db.OperatorExtensions.Add(new OperatorExtension
        {
            OperatorId = op.Id,
            Extension = request.Extension!.Trim(),
            ValidFromUtc = now
        });

        await db.SaveChangesAsync(ct);

        return Results.Ok(await MeResponse.CreateAsync(db, op, ct));
    }

    internal static Task CloseCurrentExtensionsAsync(
        CallCenterDbContext db,
        int operatorId,
        DateTime now,
        CancellationToken ct) =>
        db.OperatorExtensions
            .Where(x => x.OperatorId == operatorId && x.ValidToUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ValidToUtc, now), ct);
}
