using CallCenter.Core.Features.Prompts;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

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

    [Fact]
    public void A_busy_owner_is_notified_when_the_call_goes_to_the_pool()
    {
        var owner = Operator(id: 10, isBusy: true);
        var pool = Operator(id: 20);

        Assert.True(PostPrompt.ShouldNotifyBusyOwner(
            new RoutingResolution(null, pool, "INSURANCE_POOL", owner)));
    }

    [Fact]
    public void A_busy_owner_is_notified_when_the_call_goes_to_the_queue()
    {
        var owner = Operator(id: 10, isBusy: true);

        Assert.True(PostPrompt.ShouldNotifyBusyOwner(
            new RoutingResolution(null, null, "NO_OPERATOR", owner)));
    }

    [Fact]
    public void An_owner_who_is_not_busy_is_not_notified()
    {
        var owner = Operator(id: 10);
        var pool = Operator(id: 20);

        Assert.False(PostPrompt.ShouldNotifyBusyOwner(
            new RoutingResolution(null, pool, "INSURANCE_POOL", owner)));
    }

    private static RoutingOperator Operator(int id, bool isBusy = false) =>
        new(id, $"Operator {id}", "201", 1, IsOnline: true, IsBusy: isBusy, LastCallAtUtc: null);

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
