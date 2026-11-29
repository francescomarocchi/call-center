using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Insurances.Domain;
using CallCenter.Api.Features.Shared.Domain;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Cases;

public sealed record CreateCaseRequest(
    string? ExternalRef,
    string? FirstName,
    string? LastName,
    string? TaxCode,
    DateOnly? BirthDate,
    string? Phone,
    string? Email,
    string? Priority,
    string? InsuranceCode);

public static class CreateCase
{
    public static async Task<IResult> Handle(
        CreateCaseRequest request,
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

        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.FirstName))
        {
            errors["firstName"] = ["First name is required."];
        }

        if (string.IsNullOrWhiteSpace(request.LastName))
        {
            errors["lastName"] = ["Last name is required."];
        }

        if (!PhoneNumber.TryNormalize(request.Phone, out var phone))
        {
            errors["phone"] = ["Phone must be a valid international number, e.g. +393466932939."];
        }

        var requestedInsurance = request.InsuranceCode?.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(requestedInsurance) && requestedInsurance != op.Insurance.Code)
        {
            errors["insuranceCode"] = ["You can only create cases for your own insurance."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var externalRef = string.IsNullOrWhiteSpace(request.ExternalRef) ? null : request.ExternalRef.Trim();
        if (externalRef is not null && await db.Cases.AnyAsync(x => x.ExternalRef == externalRef, ct))
        {
            return Results.Problem(
                title: "Duplicate external reference",
                detail: $"A case with externalRef '{externalRef}' already exists.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (!Enum.TryParse<CasePriority>(request.Priority, ignoreCase: true, out var priority))
        {
            priority = CasePriority.Normal;
        }

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var entity = new CaseFile
        {
            ExternalRef = externalRef,
            InsuranceId = op.InsuranceId,
            FirstName = request.FirstName!.Trim(),
            LastName = request.LastName!.Trim(),
            TaxCode = string.IsNullOrWhiteSpace(request.TaxCode) ? null : request.TaxCode.Trim().ToUpperInvariant(),
            BirthDate = request.BirthDate,
            Phone = phone,
            Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            Priority = priority,
            Status = CaseStatus.New,
            MaxAttempts = settings?.DefaultMaxAttempts ?? AppDefaults.MaxAttempts,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Cases.Add(entity);
        await db.SaveChangesAsync(ct);

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == entity.Id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

        return Results.Created($"/api/cases/{entity.Id}", dto);
    }
}
