using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Features.Telephony;

public sealed record QueueParticipantDto(string Number, string Name, string SkillGroup);

public sealed record QueueDto(
    string Id,
    string Number,
    string Name,
    IReadOnlyList<QueueParticipantDto> Agents);

public sealed record ExtensionDto(string Number, string Name);

public sealed record QueueCatalogResponse(
    IReadOnlyList<QueueDto> Queues,
    IReadOnlyList<ExtensionDto> Extensions);

public sealed record QueueAgentUpdate(string Number, string? SkillGroup);

public sealed record UpdateQueueAgentsRequest(IReadOnlyList<QueueAgentUpdate>? Agents);

/// <summary>
/// Configuration endpoints for 3CX queue membership. The catalog is always
/// read from the PBX, and saving replaces the queue's agent list through XAPI.
/// </summary>
public static class ManageQueues
{
    public static async Task<IResult> List(
        IQueueDirectoryService directory,
        CancellationToken ct)
    {
        try
        {
            var queuesTask = directory.ListQueuesAsync(ct);
            var extensionsTask = directory.ListExtensionsAsync(ct);
            await Task.WhenAll(queuesTask, extensionsTask);
            var queues = await queuesTask;
            var extensions = await extensionsTask;

            return Results.Ok(new QueueCatalogResponse(
                queues.Select(ToDto).ToList(),
                extensions
                    .Select(x => new ExtensionDto(x.Number, x.Name))
                    .ToList()));
        }
        catch (ThreeCxException ex)
        {
            return Results.Problem(
                title: "3CX queues unavailable",
                detail: ex.Message,
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    public static async Task<IResult> UpdateAgents(
        string number,
        UpdateQueueAgentsRequest request,
        IQueueDirectoryService directory,
        CancellationToken ct)
    {
        if (request.Agents is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["agents"] = ["agents is required."]
            });
        }

        try
        {
            var queue = await directory.SetQueueAgentsAsync(
                number,
                request.Agents
                    .Select(x => new QueueAgentSelection(
                        x.Number ?? string.Empty,
                        x.SkillGroup))
                    .ToList(),
                ct);

            return Results.Ok(ToDto(queue));
        }
        catch (QueueNotFoundException)
        {
            return Results.Problem(
                title: "Queue not found",
                detail: $"Queue {number} is not defined on the PBX.",
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (QueueAgentValidationException ex)
        {
            return Results.ValidationProblem(ex.Errors);
        }
        catch (ThreeCxException ex)
        {
            return Results.Problem(
                title: "3CX queue update failed",
                detail: ex.Message,
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    private static QueueDto ToDto(PbxQueue queue) =>
        new(
            queue.Id,
            queue.Number,
            queue.Name,
            queue.Agents
                .Select(x => new QueueParticipantDto(x.Number, x.Name, x.SkillGroup))
                .ToList());
}
