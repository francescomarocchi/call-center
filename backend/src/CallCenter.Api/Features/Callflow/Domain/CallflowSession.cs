namespace CallCenter.Api.Domain;

/// <summary>
/// One incoming call as registered by the 3CX Call Script. The script asks for
/// a decision, routes the call itself and reports the outcome back.
/// </summary>
public sealed class CallflowSession
{
    public Guid Id { get; set; }
    public string CallflowCallId { get; set; } = string.Empty;

    public string CallerNumber { get; set; } = string.Empty;
    public string? CallerName { get; set; }
    public string Did { get; set; } = string.Empty;

    public string Status { get; set; } = "Decided";
    public string ReasonCode { get; set; } = "NO_CASE";

    public int? CaseId { get; set; }
    public CaseFile? Case { get; set; }
    public int? InsuranceId { get; set; }
    public Insurance? Insurance { get; set; }
    public int? OperatorId { get; set; }
    public Operator? Operator { get; set; }
    public string? Extension { get; set; }

    public long? CallRecordId { get; set; }
    public CallRecord? CallRecord { get; set; }

    public DateTime ReceivedAtUtc { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public string? EndReason { get; set; }
}
