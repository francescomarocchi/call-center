using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Insurances.Domain;

namespace CallCenter.Api.Features.Cases.Domain;

public enum CaseStatus
{
    New,
    Assigned,
    InProgress,
    Closed
}

public enum CasePriority
{
    Low,
    Normal,
    High
}

public sealed class CaseFile
{
    public int Id { get; set; }
    public string? ExternalRef { get; set; }
    public int InsuranceId { get; set; }
    public Insurance Insurance { get; set; } = null!;

    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? TaxCode { get; set; }
    public DateOnly? BirthDate { get; set; }
    public string Phone { get; set; } = string.Empty;
    public string? Email { get; set; }

    public CaseStatus Status { get; set; } = CaseStatus.New;
    public CasePriority Priority { get; set; } = CasePriority.Normal;

    public int? AssignedOperatorId { get; set; }
    public Operator? AssignedOperator { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
