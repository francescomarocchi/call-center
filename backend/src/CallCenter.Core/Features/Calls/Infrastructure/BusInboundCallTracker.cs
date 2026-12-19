using CallCenter.Contracts.Pbx;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Calls.Infrastructure;

/// <summary>
/// Core command adapter: starting/case-link updates are sent as commands to
/// the PBX edge tracker; live state comes back as edge events.
/// </summary>
public sealed class BusInboundCallTracker(
    IPbxEdgeGateway edge,
    ILogger<BusInboundCallTracker> logger) : IInboundCallTracker
{
    public async Task StartAsync(
        Guid interactionId,
        long recordId,
        int operatorId,
        string extension,
        string phone,
        int? caseId,
        CancellationToken ct = default)
    {
        try
        {
            await edge.StartInboundTrackingAsync(
                new PbxStartInboundTrackingCommand(
                    interactionId,
                    recordId,
                    operatorId,
                    extension,
                    phone,
                    caseId),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Could not start inbound tracking for record {RecordId}.",
                recordId);
        }
    }

    public async Task SetCaseAsync(long recordId, int caseId, CancellationToken ct = default)
    {
        try
        {
            await edge.SetTrackedCallCaseAsync(
                new PbxSetTrackedCallCaseCommand(recordId, caseId),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(
                ex,
                "Could not update tracked call case for record {RecordId}.",
                recordId);
        }
    }
}
