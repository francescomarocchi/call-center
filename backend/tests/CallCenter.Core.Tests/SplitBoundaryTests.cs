using System.Text.Json;
using CallCenter.Contracts;
using CallCenter.Contracts.Pbx;
using CallCenter.Contracts.Realtime;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using CallCenter.Realtime;

namespace CallCenter.Core.Tests;

public sealed class SplitBoundaryTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Local_realtime_adapter_implements_the_publisher_port()
    {
        IRealtimePublisher publisher = new RealtimeConnections();
        var presence = new SharedOperatorPresence(new InMemorySharedStateStore());

        await publisher.SendToOperatorAsync(42, new { type = RealtimeMessageTypes.CallEnded }, CancellationToken.None);
        await publisher.BroadcastAsync(new { type = RealtimeMessageTypes.TelephonyStatus }, CancellationToken.None);
        Assert.False(await presence.IsOnlineAsync(42));
        await presence.OnlineAsync(42, "conn-1");
        Assert.True(await presence.IsOnlineAsync(42));
        await presence.OfflineAsync(42, "conn-1");
        Assert.False(await presence.IsOnlineAsync(42));
    }

    [Fact]
    public void Pbx_event_envelope_round_trips_with_web_json_casing()
    {
        var envelope = new PbxEventEnvelope(
            "evt-1",
            PbxEventTypes.InboundRouted,
            ContractVersions.PbxEventEnvelope,
            new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc),
            CorrelationId: "call-1",
            OperatorId: 7,
            CallId: 1001,
            ParticipantId: 55,
            Sequence: 2,
            Payload: JsonDocument.Parse("""{"extension":"201"}""").RootElement.Clone());

        var json = JsonSerializer.Serialize(envelope, WebJson);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("evt-1", root.GetProperty("eventId").GetString());
        Assert.Equal(PbxEventTypes.InboundRouted, root.GetProperty("type").GetString());
        Assert.Equal(ContractVersions.PbxEventEnvelope, root.GetProperty("version").GetInt32());
        Assert.Equal("201", root.GetProperty("payload").GetProperty("extension").GetString());
        Assert.Equal(55, root.GetProperty("participantId").GetInt32());
    }

    [Fact]
    public void Pbx_command_envelope_serializes_with_timeout()
    {
        var command = new PbxCommandEnvelope(
            "cmd-1",
            PbxCommandTypes.ReplaceQueueAgents,
            ContractVersions.PbxCommandEnvelope,
            new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc),
            TimeoutMs: 5_000);

        var json = JsonSerializer.Serialize(command, WebJson);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal(PbxCommandTypes.ReplaceQueueAgents, root.GetProperty("type").GetString());
        Assert.Equal(5_000, root.GetProperty("timeoutMs").GetInt32());
    }
}
