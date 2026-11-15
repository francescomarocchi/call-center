namespace CallCenter.Api.Domain;

public sealed class Insurance
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public ICollection<Operator> Operators { get; set; } = new List<Operator>();
    public ICollection<CaseFile> Cases { get; set; } = new List<CaseFile>();
}

public sealed class Operator
{
    public int Id { get; set; }
    public string CognitoSub { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public int InsuranceId { get; set; }
    public Insurance Insurance { get; set; } = null!;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public ICollection<OperatorExtension> Extensions { get; set; } = new List<OperatorExtension>();
}

public sealed class OperatorExtension
{
    public long Id { get; set; }
    public int OperatorId { get; set; }
    public Operator Operator { get; set; } = null!;
    public string Extension { get; set; } = string.Empty;
    public DateTime ValidFromUtc { get; set; }
    public DateTime? ValidToUtc { get; set; }
}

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
