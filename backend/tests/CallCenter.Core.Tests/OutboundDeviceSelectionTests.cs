using System.Text.Json;

namespace CallCenter.Core.Tests;

public sealed class OutboundDeviceSelectionTests
{
    [Fact]
    public void Parses_devices_from_value_wrapper_and_ignores_malformed_entries()
    {
        var devices = OutboundCallService.ParseOutboundDevices(Json("""
            {
              "value": [
                { "device_id": "mobile-1", "user_agent": "3CX Mobile Client" },
                { "device_id": "" },
                null,
                { "device_id": "win-1", "user_agent": "3CXPhone for Windows 20.0.1284.0" }
              ]
            }
            """));

        Assert.Equal(new[] { "mobile-1", "win-1" }, devices.Select(x => x.Id));
        Assert.Equal("3CX Mobile Client", devices[0].UserAgent);
        Assert.Equal("3CXPhone for Windows 20.0.1284.0", devices[1].UserAgent);
    }

    [Fact]
    public void Default_order_prefers_desktop_then_other_registered_devices()
    {
        var devices = new[]
        {
            new OutboundCallService.OutboundDevice("mobile-1", "3CX Mobile Client"),
            new OutboundCallService.OutboundDevice("win-1", "3CXPhone for Windows 20.0.1284.0"),
            new OutboundCallService.OutboundDevice("web-1", "3CX Web Client")
        };

        var ordered = OutboundCallService.OrderOutboundDevices(devices, "");

        Assert.Equal(new[] { "win-1", "web-1", "mobile-1" }, ordered.Select(x => x.Id));
    }

    [Fact]
    public void Preferred_substring_prioritizes_matching_device_before_desktop()
    {
        var devices = new[]
        {
            new OutboundCallService.OutboundDevice("mobile-1", "3CX Mobile Client"),
            new OutboundCallService.OutboundDevice("win-1", "3CXPhone for Windows 20.0.1284.0")
        };

        var ordered = OutboundCallService.OrderOutboundDevices(devices, "mobile");

        Assert.Equal(new[] { "mobile-1", "win-1" }, ordered.Select(x => x.Id));
    }

    [Fact]
    public void Preferred_substring_matches_device_id_case_insensitively()
    {
        var devices = new[]
        {
            new OutboundCallService.OutboundDevice("mobile-1", "3CX Mobile Client"),
            new OutboundCallService.OutboundDevice("win-1", "3CXPhone for Windows 20.0.1284.0")
        };

        var ordered = OutboundCallService.OrderOutboundDevices(devices, "WIN-1");

        Assert.Equal(new[] { "win-1", "mobile-1" }, ordered.Select(x => x.Id));
    }

    [Fact]
    public void Unknown_preferred_substring_falls_back_to_default_desktop_first_order()
    {
        var devices = new[]
        {
            new OutboundCallService.OutboundDevice("mobile-1", "3CX Mobile Client"),
            new OutboundCallService.OutboundDevice("win-1", "3CXPhone for Windows 20.0.1284.0")
        };

        var ordered = OutboundCallService.OrderOutboundDevices(devices, "does-not-exist");

        Assert.Equal(new[] { "win-1", "mobile-1" }, ordered.Select(x => x.Id));
    }

    [Fact]
    public void Fallback_waits_for_grace_only_while_no_leg_has_been_seen()
    {
        var started = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grace = TimeSpan.FromSeconds(3);

        Assert.False(OutboundCallService.ShouldFallbackToNextDevice(
            seenLegs: false,
            started,
            started.AddMilliseconds(2900),
            grace));
        Assert.True(OutboundCallService.ShouldFallbackToNextDevice(
            seenLegs: false,
            started,
            started.AddMilliseconds(3100),
            grace));
        Assert.False(OutboundCallService.ShouldFallbackToNextDevice(
            seenLegs: true,
            started,
            started.AddSeconds(60),
            grace));
    }

    [Fact]
    public void Device_fallback_grace_defaults_to_three_seconds_and_is_clamped()
    {
        var options = new TelephonyOptions();
        Assert.Equal(TimeSpan.FromSeconds(3), options.OutboundDeviceFallbackGrace);

        options.OutboundDeviceFallbackMs = 100;
        Assert.Equal(TimeSpan.FromMilliseconds(500), options.OutboundDeviceFallbackGrace);

        options.OutboundDeviceFallbackMs = 60_000;
        Assert.Equal(TimeSpan.FromMilliseconds(15_000), options.OutboundDeviceFallbackGrace);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
