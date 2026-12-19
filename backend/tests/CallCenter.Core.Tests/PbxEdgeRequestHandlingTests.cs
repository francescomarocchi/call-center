using System.Text.Json;
using CallCenter.Contracts.Pbx;

namespace CallCenter.Core.Tests;

public sealed class PbxEdgeRequestHandlingTests
{
    [Fact]
    public async Task Participant_service_lists_requested_participant_sets()
    {
        var gateway = new StubGateway
        {
            Responder = (path, _, _) =>
                path.EndsWith("/participants", StringComparison.Ordinal)
                    ? Json("""[{"dn":"201","participants":[]}]""")
                    : Json("""[{"dn":"a21"}]"""),
        };
        var service = new CallControlParticipantService(gateway);

        var result = await service.GetParticipantsAsync(
            new PbxGetParticipantsQuery("201", true),
            CancellationToken.None);

        Assert.Equal(
            new[] { "/callcontrol/201/participants", "/callcontrol" },
            gateway.Requests.Select(x => x.Path).ToArray());
        Assert.Equal(
            "201",
            result.ExtensionParticipants!.Value[0].GetProperty("dn").GetString());
        Assert.Equal("a21", result.AllParticipants!.Value[0].GetProperty("dn").GetString());
    }

    [Fact]
    public async Task Participant_service_skips_unrequested_participant_sets()
    {
        var gateway = new StubGateway();
        var service = new CallControlParticipantService(gateway);

        var result = await service.GetParticipantsAsync(
            new PbxGetParticipantsQuery(null, false),
            CancellationToken.None);

        Assert.Empty(gateway.Requests);
        Assert.Null(result.ExtensionParticipants);
        Assert.Null(result.AllParticipants);
    }

    [Fact]
    public async Task Participant_service_reads_a_participant_snapshot()
    {
        var gateway = new StubGateway
        {
            Responder = (_, _, _) => Json("""
                {
                  "id": 96,
                  "callid": 12345,
                  "status": "Connected",
                  "party_did": "+3902",
                  "party_caller_id": "201",
                  "party_caller_name": "Agent",
                  "dn": "201",
                  "originated_by_dn": "a21",
                  "party_dn": "a21",
                  "party_dn_type": "Application"
                }
                """),
        };
        var service = new CallControlParticipantService(gateway);

        var snapshot = await service.GetParticipantAsync(
            "a21",
            96,
            CancellationToken.None);

        var request = Assert.Single(gateway.Requests);
        Assert.Equal("/callcontrol/a21/participants/96", request.Path);
        Assert.Equal(
            new PbxParticipantSnapshot(
                96,
                12345,
                "Connected",
                "+3902",
                "201",
                "Agent",
                "201",
                "a21",
                "a21",
                "Application"),
            snapshot);
    }

    [Fact]
    public async Task Participant_service_returns_null_for_a_missing_participant()
    {
        var gateway = new StubGateway();
        var service = new CallControlParticipantService(gateway);

        var snapshot = await service.GetParticipantAsync("201", 1, CancellationToken.None);

        Assert.Null(snapshot);
    }

    [Fact]
    public async Task Participant_service_routes_and_reads_the_result()
    {
        var gateway = new StubGateway
        {
            Responder = (_, _, _) => Json("""{"result":{"id":96,"callid":777}}"""),
        };
        var service = new CallControlParticipantService(gateway);

        var routed = await service.RouteAsync(
            new PbxRouteParticipantCommand("a21", 96, "201"),
            CancellationToken.None);

        var request = Assert.Single(gateway.Requests);
        Assert.Equal("/callcontrol/a21/participants/96/routeto", request.Path);
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(request.Data));
        Assert.Equal("201", payload.RootElement.GetProperty("destination").GetString());
        Assert.Equal("BasedOnDID", payload.RootElement.GetProperty("reason").GetString());
        Assert.Equal(60, payload.RootElement.GetProperty("timeout").GetInt32());
        Assert.Equal(new PbxRoutedResult(96, 777), routed);
    }

    [Fact]
    public async Task Participant_service_returns_null_when_routing_has_no_result()
    {
        var gateway = new StubGateway
        {
            Responder = (_, _, _) => Json("""{"error":"no_route"}"""),
        };
        var service = new CallControlParticipantService(gateway);

        var routed = await service.RouteAsync(
            new PbxRouteParticipantCommand("a21", 96, "201"),
            CancellationToken.None);

        Assert.Null(routed);
    }

    private static Task<JsonElement?> Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Task.FromResult<JsonElement?>(document.RootElement.Clone());
    }

    private sealed class StubGateway : ITelephonyGateway
    {
        public bool IsConnected => true;

        public List<(string Path, object? Data)> Requests { get; } = [];

        public Func<string, object?, CancellationToken, Task<JsonElement?>>? Responder { get; set; }

        public Task<JsonElement?> RequestAsync(string path, object? data, CancellationToken ct)
        {
            Requests.Add((path, data));
            return Responder?.Invoke(path, data, ct) ?? Json("null");
        }
    }
}
