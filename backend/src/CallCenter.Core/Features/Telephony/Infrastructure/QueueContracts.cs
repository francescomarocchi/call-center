namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>An agent currently configured on a 3CX queue.</summary>
public sealed record PbxQueueAgent(string Number, string Name, string SkillGroup);

/// <summary>A 3CX queue together with its agent list, read live from XAPI.</summary>
public sealed record PbxQueue(string Id, string Number, string Name, IReadOnlyList<PbxQueueAgent> Agents);

/// <summary>An extension defined on the PBX (the participant pick list).</summary>
public sealed record PbxExtension(string Number, string Name);

/// <summary>One participant requested by the operator when saving a queue.</summary>
public sealed record QueueAgentSelection(string Number, string? SkillGroup = null);

public sealed class QueueNotFoundException(string queueNumber)
    : Exception($"Queue {queueNumber} was not found on the PBX.")
{
    public string QueueNumber { get; } = queueNumber;
}

public sealed class QueueAgentValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("The queue participants are not valid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

public interface IQueueDirectoryService
{
    /// <summary>Queues with their agents, as currently configured on the PBX.</summary>
    Task<IReadOnlyList<PbxQueue>> ListQueuesAsync(CancellationToken ct);

    /// <summary>Extensions defined on the PBX, used as the participant pick list.</summary>
    Task<IReadOnlyList<PbxExtension>> ListExtensionsAsync(CancellationToken ct);

    /// <summary>
    /// Replaces the queue agent list on the PBX. XAPI has no add/remove
    /// operation: a collection PATCH must always carry the complete list.
    /// </summary>
    Task<PbxQueue> SetQueueAgentsAsync(
        string queueNumber,
        IReadOnlyList<QueueAgentSelection> agents,
        CancellationToken ct);
}

public interface IQueueStatusService
{
    Task<bool> SetQueueStatusAsync(string extension, bool loggedIn, CancellationToken ct);
}
