using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;

namespace CallCenter.Core.Features.Carbodyshops.Domain;

public sealed class Carbodyshop
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;

    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }

    public string Street { get; set; } = string.Empty;
    public string? HouseNumber { get; set; }
    public string City { get; set; } = string.Empty;
    public string? Province { get; set; }
    public string? PostalCode { get; set; }
    public string Country { get; set; } = "Italia";

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? GeocodingProvider { get; set; }
    public string? GeocodingAccuracy { get; set; }
    public string GeocodingStatus { get; set; } = GeocodingStatuses.Pending;
    public string? GeocodingError { get; set; }
    public DateTime? GeocodedAtUtc { get; set; }

    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    /// <summary>
    /// JSON document with the workshop opening hours and appointment slots.
    /// Validated server-side on every write; see <c>CarbodyshopSlots</c>.
    /// </summary>
    public string SlotsJson { get; set; } = "{\"openingHours\":{},\"slots\":[]}";

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<CarbodyshopInsurance> Insurances { get; set; } = [];
    public List<CarbodyshopAppointment> Appointments { get; set; } = [];
}

public static class GeocodingStatuses
{
    public const string Pending = "Pending";
    public const string Success = "Success";
    public const string NotFound = "NotFound";
    public const string Failed = "Failed";
    public const string Disabled = "Disabled";
    public const string Skipped = "Skipped";
}

/// <summary>
/// Many-to-many link between carbodyshops and insurers. Explicit entity so the
/// join table can gain attributes later without a schema reshape.
/// </summary>
public sealed class CarbodyshopInsurance
{
    public int CarbodyshopId { get; set; }
    public Carbodyshop Carbodyshop { get; set; } = null!;
    public int InsuranceId { get; set; }
    public Insurance Insurance { get; set; } = null!;
}

/// <summary>
/// Authoritative booking created only when a case is closed with a selected
/// appointment. The unique index and the workshop row lock guarantee that two
/// concurrent closures cannot claim overlapping slots.
/// </summary>
public sealed class CarbodyshopAppointment
{
    public long Id { get; set; }
    public int CarbodyshopId { get; set; }
    public Carbodyshop Carbodyshop { get; set; } = null!;
    public int CaseId { get; set; }
    public CaseFile Case { get; set; } = null!;
    public string SlotKey { get; set; } = string.Empty;
    public DateTime SlotStartUtc { get; set; }
    public DateTime SlotEndUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
