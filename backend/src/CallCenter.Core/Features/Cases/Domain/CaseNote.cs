using CallCenter.Core.Features.Auth.Domain;

using CallCenter.Core.Features.Shared.Domain;

namespace CallCenter.Core.Features.Cases.Domain;

/// <summary>
/// Internal notes stay in the call center; external notes are also meant for
/// the customer/company (the wireframe "Diario pratica" toggle).
/// </summary>
public enum CaseNoteVisibility
{
    Internal,
    External
}

/// <summary>
/// Operator note attached to a case. Timestamps are always written with
/// <see cref="DateTime.UtcNow"/>; MySQL stores them as naive UTC datetime(6)
/// and the API re-tags them as UTC when serialising.
/// </summary>
public sealed class CaseNote
{
    public const int MaxBodyLength = AppLimits.MaxNoteLength;

    public long Id { get; set; }

    public int CaseId { get; set; }
    public CaseFile Case { get; set; } = null!;

    public int AuthorOperatorId { get; set; }
    public Operator Author { get; set; } = null!;

    public string Body { get; set; } = string.Empty;
    public CaseNoteVisibility Visibility { get; set; } = CaseNoteVisibility.Internal;

    public DateTime CreatedAtUtc { get; set; }
}
