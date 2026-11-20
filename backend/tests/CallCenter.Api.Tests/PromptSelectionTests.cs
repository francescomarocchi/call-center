using CallCenter.Api.Features.Prompts;

namespace CallCenter.Api.Tests;

public sealed class PromptSelectionTests
{
    [Fact]
    public void No_case_is_auto_selected_or_prompted_when_none_match()
    {
        PromptCaseInfo[] cases = [];

        Assert.Null(PostPrompt.AutoSelectedCase(cases));
        Assert.False(PostPrompt.NeedsCaseSelection(cases));
    }

    [Fact]
    public void A_single_case_is_attached_without_a_prompt()
    {
        var only = Case(7);

        Assert.Same(only, PostPrompt.AutoSelectedCase([only]));
        Assert.False(PostPrompt.NeedsCaseSelection([only]));
    }

    [Fact]
    public void Several_cases_require_the_selector_and_are_not_auto_attached()
    {
        PromptCaseInfo[] cases = [Case(7), Case(8)];

        Assert.Null(PostPrompt.AutoSelectedCase(cases));
        Assert.True(PostPrompt.NeedsCaseSelection(cases));
    }

    private static PromptCaseInfo Case(int id) =>
        new(
            id,
            InsuranceId: 1,
            ExternalRef: $"CASE-{id}",
            FirstName: "Mario",
            LastName: "Rossi",
            TaxCode: null,
            Phone: "+393466932939",
            Status: "Assigned",
            AssignedOperatorId: 10,
            AssignedOperatorName: "Operator",
            CreatedAtUtc: new DateTime(2026, 11, 14, 9, 0, 0, DateTimeKind.Utc));
}
