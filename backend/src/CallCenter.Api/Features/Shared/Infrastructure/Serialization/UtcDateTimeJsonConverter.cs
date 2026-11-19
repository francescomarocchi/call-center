using System.Text.Json;
using System.Text.Json.Serialization;

namespace CallCenter.Api.Features.Shared.Infrastructure.Serialization;

/// <summary>
/// MySQL `datetime` columns have no offset and EF materialises them with
/// <see cref="DateTimeKind.Unspecified"/>. Every value in this API is written in
/// UTC, so serialise it with a trailing `Z`; otherwise the browser would parse
/// the string as local time and show a shifted date/time.
/// </summary>
public sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        var value = reader.GetDateTime();
        return value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTime value,
        JsonSerializerOptions options)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

        writer.WriteStringValue(utc);
    }
}
