using System.Text.Json;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

public sealed class ActiveCallsTests
{
    [Fact]
    public void Finds_a_call_matching_the_extension_and_last_ten_digits()
    {
        var calls = Json("""
            [
              {
                "Id": 7,
                "Caller": "201",
                "Callee": "+393466932939",
                "Status": "Connected",
                "EstablishedAt": "2026-11-12T10:00:00Z"
              }
            ]
            """);

        var match = ActiveCallsService.Find(calls, "201", "+39 346 693 2939");

        Assert.NotNull(match);
        Assert.Equal(7, match!.Id);
        Assert.Equal("Connected", match.Status);
    }

    [Fact]
    public void Falls_back_to_a_call_that_only_matches_the_extension()
    {
        var calls = Json("""
            [
              { "Id": 3, "Caller": "201", "Callee": "+393471240088", "Status": "Ringing" }
            ]
            """);

        var match = ActiveCallsService.Find(calls, "201", "+393466932939");

        Assert.NotNull(match);
        Assert.Equal(3, match!.Id);
    }

    [Fact]
    public void Phone_only_match_requires_the_opt_in_flag()
    {
        var calls = Json("""
            [
              { "Id": 4, "Caller": "+393466932939", "Callee": "805", "Status": "Ringing" }
            ]
            """);

        Assert.Null(ActiveCallsService.Find(calls, "201", "+393466932939"));
        Assert.Equal(
            4,
            ActiveCallsService.Find(calls, "201", "+393466932939", allowPhoneOnly: true)!.Id);
    }

    [Fact]
    public void Ignores_malformed_calls_and_payloads()
    {
        Assert.Null(ActiveCallsService.Find(null, "201", "+393466932939"));
        Assert.Null(ActiveCallsService.Find(Json("""{ "value": [] }"""), "201", "+393466932939"));

        var calls = Json("""
            [
              null,
              "not-an-object",
              { "Caller": "201" },
              { "Id": 9, "Caller": "202", "Callee": "+393466932939", "Status": "Ringing" },
              { "Id": 10, "Caller": "202", "Callee": "+393471240088", "Status": "Ringing" }
            ]
            """);

        Assert.Null(ActiveCallsService.Find(calls, "201", "+393466932939"));
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
