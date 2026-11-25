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
/// Terminal outcome derived from the CDR segments. Live <see cref="CallRecord.Status"/>
/// is kept separate: an answered call can end in voicemail, busy, etc.
/// </summary>
public enum CallDisposition
{
    Answered,
    Rejected,
    Busy,
    Missed,
    Abandoned,
    Voicemail,
    Failed,
    Unknown
}

/// <summary>
/// Operator-entered call summary ("Riepilogo chiamata"). One per call; it is
/// separate from <see cref="CallRecord.Disposition"/> (technical CDR fact) and
/// from the case outcome.
/// </summary>
public enum CallSummary
{
    DecisionTaken,
    CallbackAgreed,
    NotReached
}

/// <summary>Reason chosen by the operator for a "Non raggiunto" call.</summary>
public enum CallSummaryReason
{
    NoAnswer,
    Busy,
    WrongNumber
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

    /// <summary>Terminal outcome from CDR; null while the call is still live.</summary>
    public CallDisposition? Disposition { get; set; }

    /// <summary>Operator-entered summary; null until the operator closes the call.</summary>
    public CallSummary? Summary { get; set; }
    public CallSummaryReason? SummaryReason { get; set; }
    public string? SummaryNote { get; set; }

    public string Phone { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;

    public DateTime StartedAtUtc { get; set; }
    public DateTime? AnsweredAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public int? DurationSeconds { get; set; }

    // CDR-derived status durations and routing details.
    public string? QueueDn { get; set; }
    public int? QueueWaitSeconds { get; set; }
    public int? RingSeconds { get; set; }
    public int? TalkSeconds { get; set; }
    public string? TerminationReason { get; set; }
    public DateTime? ReconciledAtUtc { get; set; }

    public List<CallSegment> Segments { get; set; } = [];

    /// <summary>
    /// Full 3CX history id (<c>chid</c>/<c>HistoryIDOfTheCall</c>). It is the
    /// same UUID as CDR <c>MainCallHistoryId</c>/<c>CallHistoryId</c>, so it is
    /// the exact correlation key between the live call and CDR.
    /// </summary>
    public string? ThreeCxHistoryId { get; set; }

    public long? ThreeCxCallId { get; set; }
    public int? ThreeCxParticipantId { get; set; }
    public string? Error { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
