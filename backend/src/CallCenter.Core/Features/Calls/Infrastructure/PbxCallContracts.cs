using CallCenter.Contracts;

namespace CallCenter.Core.Features.Calls.Infrastructure;

public sealed record PbxOperatorTarget(int Id, string DisplayName, int InsuranceId);

public sealed record PbxCaseDetails(
    int Id,
    string? ExternalRef,
    string FirstName,
    string LastName,
    string? TaxCode);

public sealed record PbxCallRecordRef(long Id, int? CaseId);

public sealed record PbxQueueRecordDraft(
    int? CaseId,
    int InsuranceId,
    int OperatorId,
    string Phone,
    string Extension,
    long? CallId,
    int? ParticipantId,
    string? HistoryId);

public sealed record PbxInboundRecordDraft(
    int? CaseId,
    int? InsuranceId,
    int? OperatorId,
    string Extension,
    string Phone,
    long? CallId,
    int ParticipantId,
    DateTime StartedAtUtc);

public sealed record PbxOutboundRecordDraft(
    int CaseId,
    int InsuranceId,
    int OperatorId,
    string Phone,
    string Extension,
    DateTime StartedAtUtc);

public sealed record PbxOutboundCallRecord(
    long Id,
    string Extension,
    string Phone,
    long? ThreeCxCallId,
    DateTime? AnsweredAtUtc,
    CallLifecycle Status);

public sealed record CallRecordUpdate(
    CallLifecycle Status,
    DateTime? AnsweredAtUtc = null,
    DateTime? EndedAtUtc = null,
    int? DurationSeconds = null,
    long? ThreeCxCallId = null,
    string? Error = null);
