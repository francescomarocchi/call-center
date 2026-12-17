using CallCenter.Core.Features.Insurances.Domain;

namespace CallCenter.Core.Features.Auth.Domain;

public sealed class Operator
{
    public int Id { get; set; }
    public string CognitoSub { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public int InsuranceId { get; set; }
    public Insurance Insurance { get; set; } = null!;
    public bool IsActive { get; set; } = true;
    public bool IsPaused { get; set; }
    public DateTime? PausedAtUtc { get; set; }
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
