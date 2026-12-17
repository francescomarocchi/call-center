namespace CallCenter.PbxEdge;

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

/// <summary>
/// Persistence operations the PBX edge needs for live call orchestration.
/// Implemented in the core against MySQL; the edge only sees these methods and
/// DTOs, so it does not depend on EF Core or the core domain model.
/// </summary>
public interface IPbxCallStore
{
    Task<PbxOperatorTarget?> FindOperatorByExtensionAsync(string extension, CancellationToken ct);

    Task<PbxCaseDetails?> FindSingleCaseAsync(string phone, int insuranceId, CancellationToken ct);

    Task<bool> HasTrackedCallAsync(
        int operatorId,
        string phone,
        long? callId,
        int? participantId,
        bool hasWaitingNotice,
        CancellationToken ct);

    Task<PbxCallRecordRef?> CreateOrReuseQueueRecordAsync(
        PbxQueueRecordDraft draft,
        CancellationToken ct);

    Task<long> CreateInboundRecordAsync(PbxInboundRecordDraft draft, CancellationToken ct);

    Task<long> CreateOutboundRecordAsync(PbxOutboundRecordDraft draft, CancellationToken ct);

    Task UpdateCallRecordAsync(long recordId, CallRecordUpdate update, CancellationToken ct);

    Task<PbxOutboundCallRecord?> FindOutboundCallAsync(
        long recordId,
        int operatorId,
        CancellationToken ct);

    Task SaveOutboundHangupAsync(
        long recordId,
        CallLifecycle status,
        DateTime endedAtUtc,
        int durationSeconds,
        string? error,
        CancellationToken ct);
}
