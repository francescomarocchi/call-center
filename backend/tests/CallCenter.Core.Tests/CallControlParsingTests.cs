using System.Text.Json;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

public sealed class CallControlParsingTests
{
    [Theory]
    [InlineData("/callcontrol/201/participants/96", "201", 96)]
    [InlineData("/callcontrol/a21/participants/7", "a21", 7)]
    public void Parses_participant_entity_paths(string path, string dn, int participantId)
    {
        Assert.True(CallControlConnection.TryParseParticipantEntity(path, out var parsedDn, out var parsedId));
        Assert.Equal(dn, parsedDn);
        Assert.Equal(participantId, parsedId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/callcontrol/201")]
    [InlineData("/callcontrol/201/participants/x")]
    [InlineData("/callcontrol//participants/1")]
    public void Rejects_malformed_participant_entity_paths(string? path)
    {
        Assert.False(CallControlConnection.TryParseParticipantEntity(path, out _, out _));
    }

    [Fact]
    public void Parses_listener_packets_with_attached_data()
    {
        var packet = CallControlConnection.ParsePacket(Raw(new
        {
            @event = new
            {
                event_type = 4,
                entity = "/callcontrol/201/participants/96",
                attached_data = new { RequestID = "abc" }
            }
        }));

        Assert.NotNull(packet);
        Assert.Equal(4, packet!.EventType);
        Assert.Equal("/callcontrol/201/participants/96", packet.Entity);
        Assert.NotNull(packet.AttachedData);
        Assert.Equal("abc", packet.AttachedData!.Value.GetProperty("RequestID").GetString());
    }

    [Fact]
    public void Parses_participant_events_without_attached_data()
    {
        var packet = CallControlConnection.ParsePacket(Raw(new
        {
            @event = new
            {
                event_type = 0,
                entity = "/callcontrol/201/participants/96"
            }
        }));

        Assert.NotNull(packet);
        Assert.Equal(0, packet!.EventType);
        Assert.Equal("/callcontrol/201/participants/96", packet.Entity);
        Assert.Null(packet.AttachedData);
    }

    [Fact]
    public void Ignores_packets_without_an_event_object()
    {
        Assert.Null(CallControlConnection.ParsePacket(Raw(new { @event = (object?)null })));
        Assert.Null(CallControlConnection.ParsePacket(Raw(new { value = 1 })));
    }

    [Fact]
    public void Ignores_malformed_json()
    {
        Assert.Null(CallControlConnection.ParsePacket("not-json"u8.ToArray()));
    }

    private static byte[] Raw(object payload) =>
        JsonSerializer.SerializeToUtf8Bytes(payload);
}
