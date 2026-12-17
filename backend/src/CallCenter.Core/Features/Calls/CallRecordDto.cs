using System.Linq.Expressions;
using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Calls.Domain;

namespace CallCenter.Core.Features.Calls;

public sealed record CallRecordDto(
    long Id,
    int? CaseId,
    string? ExternalRef,
    string? FirstName,
    string? LastName,
    string? TaxCode,
    string Phone,
    string Direction,
    string Status,
    string? Disposition,
    string? Summary,
    string? SummaryReason,
    string? SummaryNote,
    string? OperatorName,
    string Extension,
    DateTime StartedAtUtc,
    DateTime? AnsweredAtUtc,
    DateTime? EndedAtUtc,
    int? DurationSeconds,
    int? QueueWaitSeconds,
    int? RingSeconds,
    int? TalkSeconds,
    string? QueueDn,
    string? TerminationReason,
    string? ThreeCxHistoryId,
    string? Error);

public static class CallRecordProjection
{
    public static readonly Expression<Func<CallRecord, CallRecordDto>> Value =
        c => new CallRecordDto(
            c.Id,
            c.CaseId,
            c.Case != null ? c.Case.ExternalRef : null,
            c.Case != null ? c.Case.FirstName : null,
            c.Case != null ? c.Case.LastName : null,
            c.Case != null ? c.Case.TaxCode : null,
            c.Phone,
            c.Direction.ToString(),
            c.Status.ToString(),
            c.Disposition != null ? c.Disposition.ToString() : null,
            c.Summary != null ? c.Summary.ToString() : null,
            c.SummaryReason != null ? c.SummaryReason.ToString() : null,
            c.SummaryNote,
            c.Operator != null ? c.Operator.DisplayName : null,
            c.Extension,
            c.StartedAtUtc,
            c.AnsweredAtUtc,
            c.EndedAtUtc,
            c.DurationSeconds,
            c.QueueWaitSeconds,
            c.RingSeconds,
            c.TalkSeconds,
            c.QueueDn,
            c.TerminationReason,
            c.ThreeCxHistoryId,
            c.Error);
}
