using CallCenter.Core.Features.Shared.Domain;

namespace CallCenter.Core.Tests;

public sealed class PhoneNumberTests
{
    [Theory]
    [InlineData("+393466932939", "+393466932939")]
    [InlineData("+39 346 693 2939", "+393466932939")]
    [InlineData("0039 346 693 2939", "+393466932939")]
    [InlineData("3466932939", "+3466932939")]
    public void Normalizes_valid_numbers(string input, string expected)
    {
        Assert.True(PhoneNumber.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("+0000000")]
    [InlineData("not-a-phone")]
    public void Rejects_invalid_numbers(string? input)
    {
        Assert.False(PhoneNumber.TryNormalize(input, out _));
    }
}

public sealed class ExtensionNumberTests
{
    [Theory]
    [InlineData("201")]
    [InlineData("20")]
    [InlineData("123456")]
    [InlineData(" 201 ")]
    public void Accepts_two_to_six_digits(string input)
    {
        Assert.True(ExtensionNumber.IsValid(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2")]
    [InlineData("1234567")]
    [InlineData("20a")]
    public void Rejects_invalid_extensions(string? input)
    {
        Assert.False(ExtensionNumber.IsValid(input));
    }
}
