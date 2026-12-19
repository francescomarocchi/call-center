namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>Queue directory port backed by edge commands/queries instead of direct 3CX access.</summary>
public sealed class BusQueueDirectoryService(IPbxEdgeGateway edge) : IQueueDirectoryService
{
    public async Task<IReadOnlyList<PbxQueue>> ListQueuesAsync(CancellationToken ct)
    {
        var catalog = await edge.GetQueueCatalogAsync(ct);
        return catalog.Queues.Select(ToCore).ToList();
    }

    public async Task<IReadOnlyList<PbxExtension>> ListExtensionsAsync(CancellationToken ct)
    {
        var catalog = await edge.GetQueueCatalogAsync(ct);
        return catalog.Extensions.Select(x => new PbxExtension(x.Number, x.Name)).ToList();
    }

    public async Task<PbxQueue> SetQueueAgentsAsync(
        string queueNumber,
        IReadOnlyList<QueueAgentSelection> agents,
        CancellationToken ct
    )
    {
        try
        {
            var queue = await edge.ReplaceQueueAgentsAsync(
                new PbxReplaceQueueAgentsCommand(
                    queueNumber,
                    agents.Select(x => new PbxQueueAgentSelection(x.Number, x.SkillGroup)).ToList()
                ),
                ct
            );
            return ToCore(queue);
        }
        catch (PbxEdgeRequestException ex) when (ex.ErrorCode == "queue_not_found")
        {
            throw new QueueNotFoundException(queueNumber);
        }
        catch (PbxEdgeRequestException ex) when (ex.ErrorCode == "queue_validation")
        {
            throw new QueueAgentValidationException(
                ex.ValidationErrors
                    ?? new Dictionary<string, string[]> { ["agents"] = [ex.Message] }
            );
        }
        catch (PbxEdgeRequestException ex)
        {
            throw new ThreeCxException(ex.Message);
        }
    }

    private static PbxQueue ToCore(PbxQueueDto queue) =>
        new(
            queue.Id,
            queue.Number,
            queue.Name,
            queue.Agents.Select(x => new PbxQueueAgent(x.Number, x.Name, x.SkillGroup)).ToList()
        );
}
