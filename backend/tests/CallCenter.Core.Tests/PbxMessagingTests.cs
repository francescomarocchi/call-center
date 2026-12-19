using System.Text.Json;
using CallCenter.Contracts.Messaging;
using CallCenter.Contracts.Pbx;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CallCenter.Core.Tests;

public sealed class PbxMessagingTests
{
    [Fact]
    public void PbxEdge_does_not_reference_core_or_realtime_assemblies()
    {
        var references = typeof(CallCenter.PbxEdge.ThreeCxConnector)
            .Assembly
            .GetReferencedAssemblies()
            .Select(x => x.Name)
            .ToArray();

        Assert.DoesNotContain("CallCenter.Core", references);
        Assert.DoesNotContain("CallCenter.Realtime", references);
    }

    [Fact]
    public void Query_envelope_and_response_round_trip_through_json()
    {
        var query = PbxMessageSerializer.Query(
            PbxQueryTypes.GetParticipants,
            new PbxGetParticipantsQuery("201", true));
        var json = JsonSerializer.Serialize(query, PbxMessageSerializer.Options);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(PbxQueryTypes.GetParticipants, root.GetProperty("type").GetString());
        Assert.Equal(ContractVersions.PbxQueryEnvelope, root.GetProperty("version").GetInt32());

        var response = new PbxResponseEnvelope(
            query.QueryId,
            Ok: true,
            Payload: PbxMessageSerializer.ToPayload(new PbxActiveCallsResult(
                JsonDocument.Parse("""[{"Id":1}]""").RootElement.Clone())));
        var decoded = PbxMessageSerializer.FromPayload<PbxActiveCallsResult>(response.Payload);
        Assert.NotNull(decoded);
        Assert.NotNull(decoded!.Calls);
        Assert.Equal(1, decoded.Calls!.Value[0].GetProperty("Id").GetInt32());
    }

    [Fact]
    public async Task In_memory_event_bus_delivers_published_events_to_the_core_processor()
    {
        var bus = new InMemoryPbxEventBus();
        var processor = new RecordingProcessor();
        var pump = new PbxCoreEventPump(bus, processor, NullLogger<PbxCoreEventPump>.Instance);
        await pump.StartAsync(CancellationToken.None);
        try
        {
            var envelope = PbxMessageSerializer.Event(
                PbxEventTypes.TelephonyStatus,
                new PbxTelephonyStatusPayload(
                    Enabled: true,
                    Connected: true,
                    AppDn: "a21",
                    Extension: "201",
                    LastError: null,
                    UpdatedAtUtc: DateTime.UtcNow));
            await bus.PublishAsync(envelope);

            var received = await processor.First.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(PbxEventTypes.TelephonyStatus, received.Type);
        }
        finally
        {
            await pump.StopAsync(CancellationToken.None);
        }
    }

    private sealed class RecordingProcessor : IPbxEventProcessor
    {
        private readonly TaskCompletionSource<PbxEventEnvelope> _first =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PbxEventEnvelope> First => _first.Task;

        public Task HandleAsync(PbxEventEnvelope envelope, CancellationToken ct = default)
        {
            _first.TrySetResult(envelope);
            return Task.CompletedTask;
        }
    }
}

public sealed class PbxEdgeGatewayTests
{
    private sealed class RecordingClient : IPbxCommandClient, IPbxQueryClient
    {
        public List<PbxCommandEnvelope> Commands { get; } = [];
        public List<PbxQueryEnvelope> Queries { get; } = [];
        public Func<PbxCommandEnvelope, PbxResponseEnvelope>? OnCommand { get; set; }
        public Func<PbxQueryEnvelope, PbxResponseEnvelope>? OnQuery { get; set; }

        public Task<PbxResponseEnvelope> SendAsync(PbxCommandEnvelope command, CancellationToken ct = default)
        {
            Commands.Add(command);
            return Task.FromResult(OnCommand?.Invoke(command) ?? new PbxResponseEnvelope(command.CommandId, Ok: true));
        }

        public Task<PbxResponseEnvelope> QueryAsync(PbxQueryEnvelope query, CancellationToken ct = default)
        {
            Queries.Add(query);
            return Task.FromResult(OnQuery?.Invoke(query) ?? new PbxResponseEnvelope(query.QueryId, Ok: true));
        }
    }

    [Fact]
    public async Task Gateway_uses_command_and_query_envelopes_without_direct_edge_references()
    {
        var client = new RecordingClient
        {
            OnQuery = envelope =>
            {
                if (envelope.Type == PbxQueryTypes.GetActiveCalls)
                {
                    using var doc = JsonDocument.Parse("""[{"Id": 9}]""");
                    return new PbxResponseEnvelope(
                        envelope.QueryId,
                        Ok: true,
                        Payload: PbxMessageSerializer.ToPayload(new PbxActiveCallsResult(
                            doc.RootElement.Clone())));
                }

                return new PbxResponseEnvelope(
                    envelope.QueryId,
                    Ok: true,
                    Payload: PbxMessageSerializer.ToPayload(new PbxQueueCatalogResult(
                        [new PbxQueueDto("45", "805", "fallback", [])],
                        [new PbxExtensionDto("201", "Agent")])));
            }
        };
        var gateway = new PbxEdgeGateway(client, client);

        await gateway.SetTrackedCallCaseAsync(new PbxSetTrackedCallCaseCommand(10, 20), CancellationToken.None);
        var catalog = await gateway.GetQueueCatalogAsync(CancellationToken.None);
        var active = await gateway.GetActiveCallsAsync(CancellationToken.None);

        var command = Assert.Single(client.Commands);
        Assert.Equal(PbxCommandTypes.SetTrackedCallCase, command.Type);
        var commandPayload = PbxMessageSerializer.FromPayload<PbxSetTrackedCallCaseCommand>(command.Payload);
        Assert.Equal(10, commandPayload!.RecordId);
        Assert.Equal(20, commandPayload.CaseId);

        Assert.Equal(
            new[] { PbxQueryTypes.GetQueueCatalog, PbxQueryTypes.GetActiveCalls },
            client.Queries.Select(x => x.Type).ToArray());
        Assert.Equal("805", Assert.Single(catalog.Queues).Number);
        Assert.NotNull(active);
        Assert.Equal(9, active!.Value[0].GetProperty("Id").GetInt32());
    }
}
