using System.Text.Json;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Calls.Infrastructure;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

public sealed class CallStatusTests
{
    [Theory]
    [InlineData("Connected", CallLifecycle.Active)]
    [InlineData("answered", CallLifecycle.Active)]
    [InlineData("Talking", CallLifecycle.Active)]
    [InlineData("Established", CallLifecycle.Active)]
    [InlineData("Active", CallLifecycle.Active)]
    [InlineData("Hold", CallLifecycle.Held)]
    [InlineData("Held", CallLifecycle.Held)]
    [InlineData("Ringing", CallLifecycle.Ringing)]
    [InlineData("Undefined", CallLifecycle.Dialing)]
    [InlineData(null, CallLifecycle.Dialing)]
    public void Maps_active_call_statuses(string? status, CallLifecycle expected)
    {
        Assert.Equal(expected, OutboundCallService.MapActiveStatus(status));
    }

    [Fact]
    public void Active_status_wins_over_ringing_participants()
    {
        var participants = new[]
        {
            new OutboundCallService.OutboundParticipant(1, 100, "Connected"),
            new OutboundCallService.OutboundParticipant(2, 100, "Ringing")
        };

        Assert.Equal(CallLifecycle.Active, OutboundCallService.MapStatus(participants));
    }

    [Fact]
    public void Held_status_wins_over_ringing_participants()
    {
        var participants = new[]
        {
            new OutboundCallService.OutboundParticipant(1, 100, "Held"),
            new OutboundCallService.OutboundParticipant(2, 100, "Ringing")
        };

        Assert.Equal(CallLifecycle.Held, OutboundCallService.MapStatus(participants));
    }

    [Fact]
    public void Ringing_and_unknown_statuses_fall_back_correctly()
    {
        Assert.Equal(
            CallLifecycle.Ringing,
            OutboundCallService.MapStatus(
                new[] { new OutboundCallService.OutboundParticipant(1, 100, "Ringing") }));

        Assert.Equal(
            CallLifecycle.Dialing,
            OutboundCallService.MapStatus(
                new[] { new OutboundCallService.OutboundParticipant(1, 100, "Undefined") }));
    }

    [Theory]
    [InlineData("Connected", CallLifecycle.Active)]
    [InlineData("answered", CallLifecycle.Active)]
    [InlineData("hold", CallLifecycle.Held)]
    [InlineData("Held", CallLifecycle.Held)]
    [InlineData("Ringing", CallLifecycle.Ringing)]
    [InlineData("Dialing", CallLifecycle.Dialing)]
    [InlineData(null, CallLifecycle.Dialing)]
    public void Maps_incoming_lifecycle_statuses(string? status, CallLifecycle expected)
    {
        Assert.Equal(expected, IncomingCallRouter.MapLifecycle(status));
    }

    [Theory]
    [InlineData("Ringing", true)]
    [InlineData("Connected", true)]
    [InlineData("Hold", true)]
    [InlineData("Held", true)]
    [InlineData("ringing", true)]
    [InlineData("Undefined", false)]
    [InlineData("Dialing", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Recognises_routable_route_point_statuses(string? status, bool expected)
    {
        Assert.Equal(expected, IncomingCallRouter.IsRoutable(status));
    }
}

public sealed class CallControlParticipantTests
{
    [Fact]
    public void Extracts_participants_of_the_requested_dn_only()
    {
        var response = Json("""
            [
              { "dn": "201", "participants": [{ "id": 1 }, { "id": 2 }] },
              { "dn": "202", "participants": [{ "id": 3 }] }
            ]
            """);

        var participants = OutboundCallService.ExtractParticipants(response, "201");

        Assert.Equal(new[] { 1, 2 }, participants.Select(x => x.Id!.Value));
    }

    [Fact]
    public void Flattens_multiple_entries_for_the_same_dn()
    {
        var response = Json("""
            [
              { "dn": "201", "participants": [{ "id": 1 }] },
              { "dn": "201", "participants": [{ "id": 2 }, { "id": 3 }] }
            ]
            """);

        var participants = OutboundCallService.ExtractParticipants(response, "201");

        Assert.Equal(new[] { 1, 2, 3 }, participants.Select(x => x.Id!.Value));
    }

    [Fact]
    public void Ignores_malformed_dns_participants_and_non_array_payloads()
    {
        Assert.Empty(OutboundCallService.ExtractParticipants(null, "201"));
        Assert.Empty(OutboundCallService.ExtractParticipants(Json("""{ "value": [] }"""), "201"));

        var response = Json("""
            [
              null,
              "not-an-object",
              { "dn": "201" },
              { "dn": "201", "participants": null },
              { "dn": "201", "participants": [null, "not-an-object", { "id": 7 }] }
            ]
            """);

        var participants = OutboundCallService.ExtractParticipants(response, "201");
        Assert.Equal(new[] { 7 }, participants.Select(x => x.Id!.Value));
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
