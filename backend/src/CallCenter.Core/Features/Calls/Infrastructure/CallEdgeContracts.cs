namespace CallCenter.Core.Features.Calls.Infrastructure;

public sealed record OutboundCallRequest(
    int OperatorId,
    string Extension,
    int CaseId,
    int InsuranceId,
    string Phone,
    string? ExternalRef,
    string? FirstName,
    string? LastName);

public sealed record OutboundCallStartResult(
    long RecordId,
    string Phone,
    string Extension,
    CallLifecycle Status,
    DateTime StartedAtUtc);

public sealed record HangupResult(bool Ok, int Dropped, string? Error);

public interface IOutboundCallService
{
    Task<OutboundCallStartResult> StartAsync(OutboundCallRequest request, CancellationToken ct);
}

public interface IInboundCallTracker
{
    Task StartAsync(
        Guid interactionId,
        long recordId,
        int operatorId,
        string extension,
        string phone,
        int? caseId,
        CancellationToken ct = default);

    Task SetCaseAsync(long recordId, int caseId, CancellationToken ct = default);
}

public interface ICallHangupService
{
    Task<HangupResult> HangupAsync(
        int operatorId,
        string kind,
        string id,
        string? mode,
        CancellationToken ct);
}
