namespace CallCenter.Core.Features.Calls.Domain;

/// <summary>
/// One CDR segment/leg of a logical call, keyed by its immutable <c>CdrId</c>.
/// The segment rows are the authoritative timeline: route point, queue,
/// extension, voicemail, external lines, transfers.
/// </summary>
public sealed class CallSegment
{
    public string CdrId { get; set; } = string.Empty;

    public long? CallRecordId { get; set; }
    public CallRecord? CallRecord { get; set; }

    public string? MainCallHistoryId { get; set; }
    public string? CallHistoryId { get; set; }
    public int? SegmentId { get; set; }

    public string? CallType { get; set; }
    public string? Direction { get; set; }
    public string? Status { get; set; }
    public bool Answered { get; set; }

    public string? SourceDn { get; set; }
    public string? DestinationDn { get; set; }
    public string? SourceCallerId { get; set; }
    public string? DestinationCallerId { get; set; }

    public DateTime StartedAtUtc { get; set; }
    public int RingingSeconds { get; set; }
    public int TalkingSeconds { get; set; }

    public string? Reason { get; set; }
    public int? ActionType { get; set; }
    public string? RawJson { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
