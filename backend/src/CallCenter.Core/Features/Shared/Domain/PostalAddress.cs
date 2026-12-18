namespace CallCenter.Core.Features.Shared.Domain;

/// <summary>
/// Structured postal address shared by customer residences and carbodyshops.
/// Legacy free-text addresses are kept in <c>cases.Address</c> for compatibility.
/// </summary>
public sealed record PostalAddress(
    string Street,
    string? HouseNumber,
    string City,
    string? Province,
    string? PostalCode,
    string Country)
{
    public string Format()
    {
        var streetLine = string.Join(' ', new[] { Street?.Trim(), HouseNumber?.Trim() }
            .Where(x => !string.IsNullOrWhiteSpace(x)));

        var cityLine = string.Join(' ', new[] { PostalCode?.Trim(), City?.Trim() }
            .Where(x => !string.IsNullOrWhiteSpace(x)));

        var parts = new List<string>();
        if (streetLine.Length > 0)
        {
            parts.Add(streetLine);
        }
        if (cityLine.Length > 0)
        {
            parts.Add(cityLine);
        }
        if (!string.IsNullOrWhiteSpace(Province))
        {
            parts.Add(Province.Trim());
        }
        if (!string.IsNullOrWhiteSpace(Country))
        {
            parts.Add(Country.Trim());
        }

        return string.Join(", ", parts);
    }

    public static string FormatLegacy(
        string? street,
        string? houseNumber,
        string? city,
        string? province,
        string? postalCode,
        string? country) =>
        new PostalAddress(
            street?.Trim() ?? string.Empty,
            string.IsNullOrWhiteSpace(houseNumber) ? null : houseNumber.Trim(),
            city?.Trim() ?? string.Empty,
            string.IsNullOrWhiteSpace(province) ? null : province.Trim(),
            string.IsNullOrWhiteSpace(postalCode) ? null : postalCode.Trim(),
            country?.Trim() ?? string.Empty).Format();
}
