using CallCenter.Api.Features.Auth.Domain;

namespace CallCenter.Api.Features.Cases.Domain;

/// <summary>
/// Operator note attached to a case. Timestamps are always written with
/// <see cref="DateTime.UtcNow"/>; MySQL stores them as naive UTC datetime(6)
/// and the API re-tags them as UTC when serialising.
/// </summary>
public sealed class CaseNote
{
    public const int MaxBodyLength = 2000;

    public long Id { get; set; }

    public int CaseId { get; set; }
    public CaseFile Case { get; set; } = null!;

    public int AuthorOperatorId { get; set; }
    public Operator Author { get; set; } = null!;

    public string Body { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }
}
