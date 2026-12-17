namespace CallCenter.Contracts;

/// <summary>Phone-number normalization shared by the core and the PBX edge.</summary>
public static class PhoneNumbers
{
    public static string Digits(string? value) =>
        new((value ?? string.Empty).Where(char.IsDigit).ToArray());
}
