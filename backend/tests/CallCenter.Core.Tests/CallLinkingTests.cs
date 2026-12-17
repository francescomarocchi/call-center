using CallCenter.Core.Features.Calls;

namespace CallCenter.Core.Tests;

public sealed class LinkCallCaseTests
{
    [Theory]
    [InlineData("+393466932939", "+393466932939")]
    [InlineData("+39 346 693 2939", "+393466932939")]
    [InlineData("0039 346 693 2939", "+393466932939")]
    [InlineData("+393466932939", "3466932939")]
    public void Accepts_the_callers_number(string caller, string casePhone)
    {
        Assert.True(LinkCallCase.SamePhoneNumber(caller, casePhone));
    }

    [Theory]
    [InlineData(null, "+393466932939")]
    [InlineData("+393466932939", null)]
    [InlineData("123", "+393466932939")]
    [InlineData("+393466932939", "+393331112222")]
    public void Rejects_a_different_or_missing_number(string? caller, string? casePhone)
    {
        Assert.False(LinkCallCase.SamePhoneNumber(caller, casePhone));
    }
}
