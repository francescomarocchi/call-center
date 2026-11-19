using System.Text.Json;
using CallCenter.Api.Features.Shared.Infrastructure.Serialization;

namespace CallCenter.Api.Tests;

public sealed class UtcDateTimeSerializationTests
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }

    [Fact]
    public void Serializes_unspecified_dates_as_utc()
    {
        var value = new DateTime(2026, 11, 18, 16, 29, 34, DateTimeKind.Unspecified);

        var json = JsonSerializer.Serialize(value, Options);

        Assert.Equal("\"2026-11-18T16:29:34Z\"", json);
    }

    [Fact]
    public void Keeps_utc_dates_unchanged()
    {
        var value = new DateTime(2026, 11, 18, 16, 29, 34, DateTimeKind.Utc);

        var json = JsonSerializer.Serialize(value, Options);

        Assert.Equal("\"2026-11-18T16:29:34Z\"", json);
    }

    [Fact]
    public void Deserializes_utc_strings_with_utc_kind()
    {
        var value = JsonSerializer.Deserialize<DateTime>("\"2026-11-18T16:29:34Z\"", Options);

        Assert.Equal(DateTimeKind.Utc, value.Kind);
        Assert.Equal(new DateTime(2026, 11, 18, 16, 29, 34, DateTimeKind.Utc), value);
    }
}
