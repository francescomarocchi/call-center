using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public sealed record SetClaimNumberRequest(string? ClaimNumber);

/// <summary>
/// A8 "Inserisci il numero di sinistro": a Channeled case moves from
/// "In attesa sinistro" to "Sinistro aperto" when the number is saved.
/// </summary>
public static class SetClaimNumber
{
    public static async Task<IResult> Handle(
        int id,
        SetClaimNumberRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var entity = await db.Cases
            .Include(x => x.LockedByOperator)
            .SingleOrDefaultAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);

        if (entity is null)
        {
            return Results.NotFound();
        }

        if (entity.LockedByOperatorId is not null && entity.LockedByOperatorId != op.Id)
        {
            return Results.Problem(
                title: "Case is locked",
                detail: $"{entity.LockedByOperator?.DisplayName ?? "Another operator"} is working on this case.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (entity.Status == CaseStatus.Closed)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "A closed case cannot be modified.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (entity.Outcome != CaseOutcome.Channeled)
        {
            return Results.Problem(
                title: "Case is not channeled",
                detail: "Only a Channeled case can receive a claim number.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (entity.ClaimStatus == ClaimStatus.Open)
        {
            return Results.Problem(
                title: "Claim already open",
                detail: $"Claim number is already {entity.ClaimNumber}.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var claimNumber = request.ClaimNumber?.Trim();
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(claimNumber))
        {
            errors["claimNumber"] = ["Claim number is required."];
        }
        else if (claimNumber.Length > AppLimits.MaxClaimNumberLength)
        {
            errors["claimNumber"] =
                [$"Claim number cannot exceed {AppLimits.MaxClaimNumberLength} characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        entity.ClaimNumber = claimNumber;
        entity.ClaimStatus = ClaimStatus.Open;
        entity.OutcomeSubstate = "Sinistro aperto";
        entity.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == entity.Id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

        return Results.Ok(dto);
    }
}
