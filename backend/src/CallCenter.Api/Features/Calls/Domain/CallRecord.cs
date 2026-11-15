using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Insurances.Domain;

namespace CallCenter.Api.Features.Calls.Domain;

public enum CallDirection
{
    Inbound,
    Outbound
}

public enum CallLifecycle
{
    Dialing,
    Ringing,
    Active,
    Held,
    Ended,
    Failed
}

/// <summary>
/// Local call ledger: one row per real call leg shown in the UI. Inbound rows
/// are created when a call is routed; outbound rows when the operator dials.
/// </summary>
public sealed class CallRecord
{
    public long Id { get; set; }

    public int? CaseId { get; set; }
    public CaseFile? Case { get; set; }
    public int? InsuranceId { get; set; }
    public Insurance? Insurance { get; set; }
    public int? OperatorId { get; set; }
    public Operator? Operator { get; set; }

    public CallDirection Direction { get; set; }
    public CallLifecycle Status { get; set; }

    public string Phone { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;

    public DateTime StartedAtUtc { get; set; }
    public DateTime? AnsweredAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public int? DurationSeconds { get; set; }

    public long? ThreeCxCallId { get; set; }
    public int? ThreeCxParticipantId { get; set; }
    public string? Error { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
