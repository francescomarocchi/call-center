namespace CallCenter.Api.Domain;

public enum RoutingOutcome
{
    Routed,
    Fallback,
    NoOperator,
    Failed
}

public sealed class RoutingDecision
{
    public long Id { get; set; }
    public int? CaseId { get; set; }
    public CaseFile? Case { get; set; }
    public int? InsuranceId { get; set; }
    public Insurance? Insurance { get; set; }
    public int? OperatorId { get; set; }
    public Operator? Operator { get; set; }
    public string? Extension { get; set; }
    public string CallerPhone { get; set; } = string.Empty;
    public string Did { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public RoutingOutcome Outcome { get; set; }
    public int ParticipantId { get; set; }
    public long? CallId { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
