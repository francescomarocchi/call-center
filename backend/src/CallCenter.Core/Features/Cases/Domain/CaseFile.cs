using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Domain;

namespace CallCenter.Core.Features.Cases.Domain;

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
/// Agreed = promised to the customer.
/// Mine = operator decision/reminder set after a missed contact.
/// Both belong to the case and are inherited by whoever handles it.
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

    /// <summary>
    /// Legacy free-text address. Structured fields below are authoritative for
    /// new edits, while this column keeps formatting compatibility and existing rows.
    /// </summary>
    public string? Address { get; set; }
    public string? AddressStreet { get; set; }
    public string? AddressHouseNumber { get; set; }
    public string? AddressCity { get; set; }
    public string? AddressProvince { get; set; }
    public string? AddressPostalCode { get; set; }
    public string? AddressCountry { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? GeocodingProvider { get; set; }
    public string? GeocodingAccuracy { get; set; }
    public string? GeocodingStatus { get; set; }
    public string? GeocodingError { get; set; }
    public DateTime? GeocodedAtUtc { get; set; }

    public CaseStatus Status { get; set; } = CaseStatus.New;
    public CasePriority Priority { get; set; } = CasePriority.Normal;

    /// <summary>Business state shown to the operator (wireframe "Stato").</summary>
    public CaseState State { get; set; } = CaseState.NewContact;

    public ClaimStatus ClaimStatus { get; set; } = ClaimStatus.NotOpen;
    public string? ClaimNumber { get; set; }
    public int ClaimLevel { get; set; } = AppDefaults.ClaimLevel;
    public string? ClaimType { get; set; }
    public string? Plate { get; set; }

    /// <summary>
    /// Attempts made so far. The maximum is global
    /// (app_settings.default_max_attempts), not stored per case.
    /// </summary>
    public int AttemptCount { get; set; }

    public List<CaseCallback> Callbacks { get; set; } = [];

    public DateTime? DueAtUtc { get; set; }

    public int? CarbodyshopId { get; set; }
    public Carbodyshop? Carbodyshop { get; set; }
    public string? WorkshopName { get; set; }
    public string? WorkshopAddress { get; set; }
    public double? WorkshopDistanceKm { get; set; }
    public int? WorkshopDurationMinutes { get; set; }
    public bool WorkshopSelectionStale { get; set; }

    /// <summary>Operator currently holding the case (single-worker lock).</summary>
    public int? LockedByOperatorId { get; set; }
    public Operator? LockedByOperator { get; set; }
    public DateTime? LockedAtUtc { get; set; }

    public CaseOutcome? Outcome { get; set; }
    public string? OutcomeSubstate { get; set; }
    public DateTime? AppointmentAtUtc { get; set; }
    public DateTime? AppointmentStartUtc { get; set; }
    public DateTime? AppointmentEndUtc { get; set; }
    public string? AppointmentSlotKey { get; set; }

    public int? AssignedOperatorId { get; set; }
    public Operator? AssignedOperator { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
