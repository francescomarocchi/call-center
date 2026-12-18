using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CallCenter.Core.Features.Carbodyshops.Domain;

public sealed class CarbodyshopSlotsDocument
{
    public Dictionary<string, CarbodyshopOpeningHours>? OpeningHours { get; set; }
    public List<CarbodyshopSlotDefinition>? Slots { get; set; }
}

public sealed class CarbodyshopOpeningHours
{
    public string? OpensAt { get; set; }
    public string? ClosesAt { get; set; }
}

public sealed class CarbodyshopSlotDefinition
{
    public string? Key { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
}

public sealed record NormalizedSlot(string Key, DateTime StartUtc, DateTime EndUtc);

public sealed record NormalizedCarbodyshopSlots(
    IReadOnlyDictionary<string, (string OpensAt, string ClosesAt)> OpeningHours,
    IReadOnlyList<NormalizedSlot> Slots);

public sealed record SlotAvailability(
    string Key,
    DateTime StartUtc,
    DateTime EndUtc,
    bool Available,
    string? UnavailableReason);

public sealed partial class CarbodyshopSlots
{
    public const int DefaultOpeningHourStart = 8;
    public const string DefaultJson = "{\"openingHours\":{},\"slots\":[]}";

    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    [GeneratedRegex(@"^([01]\d|2[0-3]):[0-5]\d$", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    public static bool TryValidate(JsonElement? input, out string canonicalJson, out List<string> errors)
    {
        errors = [];
        canonicalJson = DefaultJson;

        if (input is null || input.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return true;
        }

        CarbodyshopSlotsDocument? document;
        try
        {
            document = input.Value.Deserialize<CarbodyshopSlotsDocument>(ReadOptions);
        }
        catch (JsonException ex)
        {
            errors.Add($"Slots must be a valid JSON object with openingHours and slots: {ex.Message}");
            return false;
        }

        if (document is null)
        {
            errors.Add("Slots must be a valid JSON object.");
            return false;
        }

        return TryNormalize(document, out canonicalJson, out errors);
    }

    public static bool TryParse(string? json, out NormalizedCarbodyshopSlots? slots, out List<string> errors)
    {
        errors = [];
        slots = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        CarbodyshopSlotsDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<CarbodyshopSlotsDocument>(json, ReadOptions);
        }
        catch (JsonException ex)
        {
            errors.Add($"Stored slots are not valid JSON: {ex.Message}");
            return false;
        }

        if (document is null)
        {
            errors.Add("Stored slots are empty.");
            return false;
        }

        if (!TryNormalize(document, out _, out errors))
        {
            return false;
        }

        // Normalize in-memory for callers.
        var opening = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        if (document.OpeningHours is not null)
        {
            foreach (var pair in document.OpeningHours)
            {
                opening[pair.Key.Trim().ToLowerInvariant()] = (pair.Value.OpensAt!.Trim(), pair.Value.ClosesAt!.Trim());
            }
        }

        var list = (document.Slots ?? [])
            .Select(x => new NormalizedSlot(
                x.Key!.Trim(),
                NormalizeUtc(x.StartUtc!.Value),
                NormalizeUtc(x.EndUtc!.Value)))
            .OrderBy(x => x.StartUtc)
            .ToList();

        slots = new NormalizedCarbodyshopSlots(opening, list);
        return true;
    }

    public static bool TryValidateRawJson(string? rawJson, out string canonicalJson, out List<string> errors)
    {
        errors = [];
        canonicalJson = DefaultJson;
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(rawJson, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
            return TryValidate(document.RootElement, out canonicalJson, out errors);
        }
        catch (JsonException ex)
        {
            errors.Add($"Slots must be valid JSON: {ex.Message}");
            return false;
        }
    }

    public static IReadOnlyList<SlotAvailability> GetAvailability(
        NormalizedCarbodyshopSlots definition,
        IEnumerable<(DateTime StartUtc, DateTime EndUtc)> occupied,
        DateTime nowUtc)
    {
        var reservations = occupied.ToList();
        var result = new List<SlotAvailability>(definition.Slots.Count);

        foreach (var slot in definition.Slots.OrderBy(x => x.StartUtc))
        {
            string? reason = null;
            if (slot.StartUtc <= nowUtc)
            {
                reason = "Past";
            }
            else if (reservations.Any(x => Overlaps(
                slot.StartUtc, slot.EndUtc, x.StartUtc, x.EndUtc)))
            {
                reason = "Occupied";
            }

            result.Add(new SlotAvailability(
                slot.Key,
                slot.StartUtc,
                slot.EndUtc,
                reason is null,
                reason));
        }

        return result;
    }

    public static bool Overlaps(
        DateTime startAUtc,
        DateTime endAUtc,
        DateTime startBUtc,
        DateTime endBUtc) =>
        startAUtc < endBUtc && startBUtc < endAUtc;

    public static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    public static string FormatLocalTime(DateTime value) =>
        value.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static bool TryNormalize(
        CarbodyshopSlotsDocument document,
        out string canonicalJson,
        out List<string> errors)
    {
        errors = [];
        canonicalJson = DefaultJson;

        var opening = new Dictionary<string, CarbodyshopOpeningHours>(StringComparer.OrdinalIgnoreCase);
        if (document.OpeningHours is not null)
        {
            foreach (var pair in document.OpeningHours)
            {
                var day = pair.Key?.Trim();
                if (string.IsNullOrWhiteSpace(day) || day.Length > 32)
                {
                    errors.Add("Each openingHours key must be a day name up to 32 characters.");
                    continue;
                }

                var hours = pair.Value;
                if (hours is null)
                {
                    errors.Add($"openingHours.{day} must define opensAt and closesAt.");
                    continue;
                }

                var opensAt = hours.OpensAt?.Trim();
                var closesAt = hours.ClosesAt?.Trim();
                var validOpen = !string.IsNullOrWhiteSpace(opensAt) && TimePattern().IsMatch(opensAt);
                var validClose = !string.IsNullOrWhiteSpace(closesAt) && TimePattern().IsMatch(closesAt);
                if (!validOpen)
                {
                    errors.Add($"openingHours.{day}.opensAt must use HH:mm.");
                }
                if (!validClose)
                {
                    errors.Add($"openingHours.{day}.closesAt must use HH:mm.");
                }
                if (validOpen && validClose && string.CompareOrdinal(opensAt, closesAt) >= 0)
                {
                    errors.Add($"openingHours.{day}: closesAt must be after opensAt.");
                }

                opening[day.ToLowerInvariant()] = new CarbodyshopOpeningHours
                {
                    OpensAt = opensAt,
                    ClosesAt = closesAt,
                };
            }
        }

        var slots = new List<NormalizedSlot>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (document.Slots is not null)
        {
            foreach (var slot in document.Slots)
            {
                if (slot is null)
                {
                    errors.Add("Slots cannot contain null entries.");
                    continue;
                }

                var key = slot.Key?.Trim();
                if (string.IsNullOrWhiteSpace(key) || key.Length > 64)
                {
                    errors.Add("Each slot must have a key up to 64 characters.");
                    key = string.Empty;
                }
                else if (!keys.Add(key))
                {
                    errors.Add($"Duplicate slot key '{key}'.");
                }

                if (slot.StartUtc is null || slot.EndUtc is null)
                {
                    errors.Add($"Slot '{key}' must define startUtc and endUtc.");
                    continue;
                }

                var start = NormalizeUtc(slot.StartUtc.Value);
                var end = NormalizeUtc(slot.EndUtc.Value);
                if (start >= end)
                {
                    errors.Add($"Slot '{key}' must end after it starts.");
                    continue;
                }

                if (key.Length > 0 &&
                    slots.Any(existing => Overlaps(existing.StartUtc, existing.EndUtc, start, end)))
                {
                    errors.Add($"Slot '{key}' overlaps another slot.");
                    continue;
                }

                if (key.Length > 0)
                {
                    slots.Add(new NormalizedSlot(key, start, end));
                }
            }
        }

        if (errors.Count > 0)
        {
            return false;
        }

        var normalizedSlots = slots
            .OrderBy(x => x.StartUtc)
            .Select(x => new CarbodyshopSlotDefinition
            {
                Key = x.Key,
                StartUtc = x.StartUtc,
                EndUtc = x.EndUtc,
            })
            .ToList();

        canonicalJson = JsonSerializer.Serialize(
            new
            {
                openingHours = opening,
                slots = normalizedSlots,
            },
            WriteOptions);

        return true;
    }
}
