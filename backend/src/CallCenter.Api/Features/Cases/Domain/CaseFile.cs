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

/// <summary>
/// Business state from the operator-flow wireframe. It is intentionally separate
/// from <see cref="CaseStatus"/>, which still drives assignment and telephony.
/// </summary>
public enum CaseState
{
    NewContact,
    ToCallBack,
    Channeled,
    NotChanneled,
    NotChannelable
}

/// <summary>Claim ("sinistro") lifecycle. The number is set when the claim opens.</summary>
public enum ClaimStatus
{
    NotOpen,
    Open
}

/// <summary>
/// Agreed = promised to the customer and shown to everyone.
/// Mine = a personal reminder set by the operator after a missed contact.
/// </summary>
public enum CallbackKind
{
    Agreed,
    Mine
}

/// <summary>Final, once-per-case outcome.</summary>
public enum CaseOutcome
{
    Channeled,
    NotChanneled,
    NotChannelable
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
    public string? Address { get; set; }

    public CaseStatus Status { get; set; } = CaseStatus.New;
    public CasePriority Priority { get; set; } = CasePriority.Normal;

    /// <summary>Business state shown to the operator (wireframe "Stato").</summary>
    public CaseState State { get; set; } = CaseState.NewContact;

    public ClaimStatus ClaimStatus { get; set; } = ClaimStatus.NotOpen;
    public string? ClaimNumber { get; set; }
    public int ClaimLevel { get; set; } = 1;
    public string? ClaimType { get; set; }
    public string? Plate { get; set; }

    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 5;

    public DateTime? CallbackAtUtc { get; set; }
    public CallbackKind? CallbackKind { get; set; }
    public DateTime? DueAtUtc { get; set; }

    public string? WorkshopName { get; set; }
    public int? WorkshopDistanceKm { get; set; }

    /// <summary>Operator currently holding the case (single-worker lock).</summary>
    public int? LockedByOperatorId { get; set; }
    public Operator? LockedByOperator { get; set; }
    public DateTime? LockedAtUtc { get; set; }

    public CaseOutcome? Outcome { get; set; }
    public string? OutcomeSubstate { get; set; }
    public DateTime? AppointmentAtUtc { get; set; }

    public int? AssignedOperatorId { get; set; }
    public Operator? AssignedOperator { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
