using System.Text.RegularExpressions;

namespace CallCenter.Core.Features.Shared.Domain;

public static partial class PhoneNumber
{
    [GeneratedRegex(@"^\+[1-9]\d{6,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex E164();

    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var cleaned = new string(input.Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (cleaned.StartsWith("00", StringComparison.Ordinal))
        {
            cleaned = "+" + cleaned[2..];
        }

        if (!cleaned.StartsWith('+'))
        {
            cleaned = "+" + cleaned;
        }

        if (!E164().IsMatch(cleaned))
        {
            return false;
        }

        normalized = cleaned;
        return true;
    }
}

public static partial class ExtensionNumber
{
    [GeneratedRegex(@"^\d{2,6}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value.Trim());
}
