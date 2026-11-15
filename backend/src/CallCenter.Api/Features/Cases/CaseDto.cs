using System.Linq.Expressions;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Insurances.Domain;

namespace CallCenter.Api.Features.Cases;

public sealed record CaseDto(
    int Id,
    string? ExternalRef,
    string FirstName,
    string LastName,
    string? TaxCode,
    DateOnly? BirthDate,
    string Phone,
    string? Email,
    string Status,
    string Priority,
    string InsuranceCode,
    int? AssignedOperatorId,
    string? AssignedOperatorName,
    DateTime CreatedAtUtc);

public static class CaseProjection
{
    public static readonly Expression<Func<CaseFile, CaseDto>> Value =
        c => new CaseDto(
            c.Id,
            c.ExternalRef,
            c.FirstName,
            c.LastName,
            c.TaxCode,
            c.BirthDate,
            c.Phone,
            c.Email,
            c.Status.ToString(),
            c.Priority.ToString(),
            c.Insurance.Code,
            c.AssignedOperatorId,
            c.AssignedOperator != null ? c.AssignedOperator.DisplayName : null,
            c.CreatedAtUtc);
}
