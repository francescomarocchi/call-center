using CallCenter.Core.Features.Telephony;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.AspNetCore.Http;

namespace CallCenter.Core.Tests;

public sealed class ManageQueuesTests
{
    private sealed class FakeDirectory : IQueueDirectoryService
    {
        public IReadOnlyList<PbxQueue> Queues { get; set; } = [];
        public IReadOnlyList<PbxExtension> Extensions { get; set; } = [];
        public Exception? SetException { get; set; }
        public string? LastQueueNumber { get; private set; }
        public IReadOnlyList<QueueAgentSelection>? LastAgents { get; private set; }

        public Task<IReadOnlyList<PbxQueue>> ListQueuesAsync(CancellationToken ct) =>
            Task.FromResult(Queues);

        public Task<IReadOnlyList<PbxExtension>> ListExtensionsAsync(CancellationToken ct) =>
            Task.FromResult(Extensions);

        public Task<PbxQueue> SetQueueAgentsAsync(
            string queueNumber,
            IReadOnlyList<QueueAgentSelection> agents,
            CancellationToken ct)
        {
            if (SetException is not null)
            {
                throw SetException;
            }

            LastQueueNumber = queueNumber;
            LastAgents = agents;
            var queue = Queues.Single(x => x.Number == queueNumber);
            return Task.FromResult(queue with
            {
                Agents = agents
                    .Select(x => new PbxQueueAgent(
                        x.Number,
                        Extensions.FirstOrDefault(e => e.Number == x.Number)?.Name ?? string.Empty,
                        x.SkillGroup ?? string.Empty))
                    .ToList()
            });
        }
    }

    private static readonly PbxQueue Fallback = new(
        "45",
        "805",
        "fallback",
        [new PbxQueueAgent("201", "Francesco Marocchi", "1")]);

    [Fact]
    public async Task List_returns_queues_and_extensions_from_the_pbx()
    {
        var directory = new FakeDirectory
        {
            Queues =
            [
                Fallback,
                new PbxQueue("46", "810", "sales", []),
            ],
            Extensions =
            [
                new PbxExtension("100", "Alessandro Bosso"),
                new PbxExtension("201", "Francesco Marocchi"),
                new PbxExtension("202", "Domenico Ventura"),
            ],
        };

        var result = await ManageQueues.List(directory, CancellationToken.None);

        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<QueueCatalogResponse>>(result);
        var catalog = Assert.IsType<QueueCatalogResponse>(ok.Value);
        Assert.Equal(2, catalog.Queues.Count);
        Assert.Equal("805", catalog.Queues[0].Number);
        Assert.Equal("201", Assert.Single(catalog.Queues[0].Agents).Number);
        Assert.Equal(3, catalog.Extensions.Count);
    }

    [Fact]
    public async Task UpdateAgents_requires_an_agents_list()
    {
        var result = await ManageQueues.UpdateAgents(
            "805",
            new UpdateQueueAgentsRequest(null),
            new FakeDirectory(),
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status400BadRequest,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task UpdateAgents_returns_404_when_the_queue_is_not_on_the_pbx()
    {
        var result = await ManageQueues.UpdateAgents(
            "999",
            new UpdateQueueAgentsRequest([new QueueAgentUpdate("201", null)]),
            new FakeDirectory { SetException = new QueueNotFoundException("999") },
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status404NotFound,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task UpdateAgents_returns_validation_errors_from_the_directory()
    {
        var result = await ManageQueues.UpdateAgents(
            "805",
            new UpdateQueueAgentsRequest([new QueueAgentUpdate("999", null)]),
            new FakeDirectory
            {
                SetException = new QueueAgentValidationException(
                    new Dictionary<string, string[]>
                    {
                        ["agents"] = ["Extension 999 is not defined on the PBX."]
                    })
            },
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status400BadRequest,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task UpdateAgents_sends_the_selection_and_returns_the_pbx_queue()
    {
        var directory = new FakeDirectory
        {
            Queues = [Fallback],
            Extensions =
            [
                new PbxExtension("201", "Francesco Marocchi"),
                new PbxExtension("202", "Domenico Ventura"),
            ],
        };

        var result = await ManageQueues.UpdateAgents(
            "805",
            new UpdateQueueAgentsRequest(
            [
                new QueueAgentUpdate("201", "1"),
                new QueueAgentUpdate("202", null),
            ]),
            directory,
            CancellationToken.None);

        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<QueueDto>>(result);
        var queue = Assert.IsType<QueueDto>(ok.Value);
        Assert.Equal("805", queue.Number);
        Assert.Equal(2, queue.Agents.Count);
        Assert.Equal("1", queue.Agents[0].SkillGroup);
        Assert.Equal("805", directory.LastQueueNumber);
        Assert.Equal(2, directory.LastAgents?.Count);
    }
}
