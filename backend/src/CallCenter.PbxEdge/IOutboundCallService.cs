namespace CallCenter.PbxEdge;

/// <summary>Command port for starting an outbound call. In-process now; a remote edge adapter can implement the same contract later.</summary>
public interface IOutboundCallService
{
    Task<OutboundCallStartResult> StartAsync(OutboundCallRequest request, CancellationToken ct);
}
