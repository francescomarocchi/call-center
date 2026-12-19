namespace CallCenter.Core.Features.Telephony.Infrastructure;

public sealed class BusQueueStatusService(IPbxEdgeGateway edge) : IQueueStatusService
{
    public Task<bool> SetQueueStatusAsync(string extension, bool loggedIn, CancellationToken ct) =>
        edge.SetQueueStatusAsync(new PbxSetQueueStatusCommand(extension, loggedIn), ct);
}
