using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

public sealed class RoutingUtilityTests
{
    [Theory]
    [InlineData("+39 346 693 2939", "393466932939")]
    [InlineData("0039-346-693-2939", "00393466932939")]
    [InlineData("3466932939", "3466932939")]
    [InlineData(null, "")]
    public void Digits_keeps_only_numeric_characters(string? input, string expected)
    {
        Assert.Equal(expected, RoutingResolver.Digits(input ?? string.Empty));
    }

    [Fact]
    public void Telephony_options_normalize_the_host_and_did()
    {
        var options = new TelephonyOptions
        {
            Host = " https://pbx.example.com/ ",
            IncomingDid = "+39 0244 401621"
        };

        Assert.Equal("pbx.example.com", options.NormalizedHost);
        Assert.Equal("390244401621", options.NormalizedDid);
    }
}
