using CallCenter.Contracts.Pbx;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Calls.Infrastructure;

/// <summary>
/// Core-side outbound call orchestration: creates the ledger row, sends the
/// make-call command to the PBX edge and returns immediately. The edge tracker
/// publishes call state/end events, which the core event processor applies.
/// </summary>
public sealed class OutboundCallCoordinator(
    PbxCallStore store,
    IPbxEdgeGateway edge,
    ILogger<OutboundCallCoordinator> logger) : IOutboundCallService
{
    public async Task<OutboundCallStartResult> StartAsync(
        OutboundCallRequest request,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var recordId = await store.CreateOutboundRecordAsync(
            new PbxOutboundRecordDraft(
                request.CaseId,
                request.InsuranceId,
                request.OperatorId,
                request.Phone,
                request.Extension,
                now),
            ct);

        try
        {
            await edge.MakeOutboundCallAsync(
                new PbxMakeOutboundCallCommand(
                    recordId,
                    request.OperatorId,
                    request.Extension,
                    request.CaseId,
                    request.InsuranceId,
                    request.Phone,
                    request.ExternalRef,
                    request.FirstName,
                    request.LastName,
                    now),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var error = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
            await store.UpdateCallRecordAsync(
                recordId,
                new CallRecordUpdate(
                    CallLifecycle.Failed,
                    null,
                    DateTime.UtcNow,
                    0,
                    null,
                    error),
                CancellationToken.None);
            logger.LogWarning(
                ex,
                "Outbound call for record {RecordId} failed before a call leg was created.",
                recordId);
            throw new InvalidOperationException(ex.Message, ex);
        }

        return new OutboundCallStartResult(
            recordId,
            request.Phone,
            request.Extension,
            CallLifecycle.Dialing,
            now);
    }
}
