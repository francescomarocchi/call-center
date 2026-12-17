using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

public sealed class RoutingResolverTests
{
    [Fact]
    public void Selects_a_case_whose_operator_is_online()
    {
        var newestAxaCase = Case(id: 1, insuranceId: 1, ownerId: 10, createdAt: Utc(2026, 11, 14));
        var olderGeneraliCase = Case(id: 2, insuranceId: 2, ownerId: 20, createdAt: Utc(2026, 10, 1));

        var resolution = RoutingResolver.SelectBest(
            [newestAxaCase, olderGeneraliCase],
            [
                Operator(id: 10, insuranceId: 1, isOnline: false),
                Operator(id: 20, insuranceId: 2, isOnline: true)
            ]);

        Assert.NotNull(resolution);
        Assert.Equal(olderGeneraliCase.Id, resolution!.Case!.Id);
        Assert.Equal(20, resolution.Operator!.Id);
        Assert.Equal("CASE_OWNER", resolution.Reason);
    }

    [Fact]
    public void Does_not_route_unassigned_cases()
    {
        var unassignedCase = Case(id: 1, insuranceId: 1);

        Assert.Null(RoutingResolver.SelectBest(
            [unassignedCase],
            [Operator(id: 10, insuranceId: 1)]));
    }

    [Fact]
    public void Can_offer_an_unassigned_case_to_the_pool_when_allowed()
    {
        var unassignedCase = Case(id: 1, insuranceId: 1);

        var resolution = RoutingResolver.SelectBest(
            [unassignedCase],
            [Operator(id: 10, insuranceId: 1)],
            allowUnassignedCases: true);

        Assert.NotNull(resolution);
        Assert.Equal(unassignedCase.Id, resolution!.Case!.Id);
        Assert.Equal(10, resolution.Operator!.Id);
        Assert.Equal("INSURANCE_POOL", resolution.Reason);
    }

    [Fact]
    public void Prefers_the_case_owner_over_another_available_operator()
    {
        var ownedCase = Case(id: 1, insuranceId: 1, ownerId: 10);
        var poolOperator = Operator(id: 20, insuranceId: 1, lastCallAt: Utc(2026, 1, 1));
        var owner = Operator(id: 10, insuranceId: 1, lastCallAt: Utc(2026, 11, 1));

        var resolution = RoutingResolver.SelectBest(
            [ownedCase],
            [owner, poolOperator]);

        Assert.NotNull(resolution);
        Assert.Equal(10, resolution!.Operator!.Id);
        Assert.Equal("CASE_OWNER", resolution.Reason);
    }

    [Fact]
    public void Skips_operators_that_are_busy_or_offline()
    {
        var caseRow = Case(id: 1, insuranceId: 1, ownerId: 10);

        Assert.Null(RoutingResolver.SelectBest(
            [caseRow],
            [Operator(id: 10, insuranceId: 1, isBusy: true)]));

        Assert.Null(RoutingResolver.SelectBest(
            [caseRow],
            [Operator(id: 10, insuranceId: 1, isOnline: false)]));
    }

    [Fact]
    public void Exposes_the_busy_owner_even_when_the_pool_takes_the_call()
    {
        var caseRow = Case(id: 1, insuranceId: 1, ownerId: 10);

        var resolution = RoutingResolver.SelectBest(
            [caseRow],
            [
                Operator(id: 10, insuranceId: 1, isBusy: true),
                Operator(id: 20, insuranceId: 1)
            ]);

        Assert.NotNull(resolution);
        Assert.Equal(20, resolution!.Operator!.Id);
        Assert.Equal(10, resolution.PreferredOwner!.Id);
        Assert.True(resolution.PreferredOwner.IsBusy);
    }

    [Fact]
    public void Chooses_the_least_recently_called_available_operator()
    {
        var caseRow = Case(id: 1, insuranceId: 1, ownerId: 999);

        var resolution = RoutingResolver.SelectBest(
            [caseRow],
            [
                Operator(id: 10, insuranceId: 1, lastCallAt: Utc(2026, 11, 1)),
                Operator(id: 20, insuranceId: 1, lastCallAt: Utc(2026, 9, 1)),
                Operator(id: 30, insuranceId: 1, lastCallAt: null)
            ]);

        Assert.NotNull(resolution);
        Assert.Equal(30, resolution!.Operator!.Id);
    }

    [Fact]
    public void Ignores_an_owner_who_belongs_to_another_insurance()
    {
        var generaliCase = Case(id: 5, insuranceId: 2, ownerId: 10);

        var resolution = RoutingResolver.SelectBest(
            [generaliCase],
            [
                Operator(id: 10, insuranceId: 1),
                Operator(id: 20, insuranceId: 2)
            ]);

        Assert.NotNull(resolution);
        Assert.Equal(20, resolution!.Operator!.Id);
        Assert.Equal("INSURANCE_POOL", resolution.Reason);
    }

    [Fact]
    public void Only_picks_extensions_offered_by_the_call_script()
    {
        var caseRow = Case(id: 1, insuranceId: 1, ownerId: 10);
        var operatorRow = Operator(id: 10, insuranceId: 1);

        Assert.Null(RoutingResolver.SelectBest(
            [caseRow],
            [operatorRow],
            allowedExtensions: new HashSet<string>(["305"])));

        var resolution = RoutingResolver.SelectBest(
            [caseRow],
            [operatorRow],
            allowedExtensions: new HashSet<string>(["201"]));

        Assert.NotNull(resolution);
        Assert.Equal(10, resolution!.Operator!.Id);
    }

    [Fact]
    public void Newest_case_breaks_a_fully_equal_tie()
    {
        var older = Case(id: 1, insuranceId: 1, ownerId: 10, createdAt: Utc(2026, 1, 1));
        var newer = Case(id: 2, insuranceId: 1, ownerId: 10, createdAt: Utc(2026, 2, 1));

        var resolution = RoutingResolver.SelectBest(
            [older, newer],
            [Operator(id: 10, insuranceId: 1, lastCallAt: null)]);

        Assert.NotNull(resolution);
        Assert.Equal(newer.Id, resolution!.Case!.Id);
    }

    private static RoutingCase Case(
        int id,
        int insuranceId,
        int? ownerId = null,
        DateTime? createdAt = null) =>
        new(
            id,
            insuranceId,
            ownerId,
            "+393466932939",
            $"CASE-{id}",
            "Mario",
            "Rossi",
            null,
            createdAt ?? Utc(2026, 1, 1));

    private static RoutingOperator Operator(
        int id,
        int insuranceId,
        bool isOnline = true,
        bool isBusy = false,
        DateTime? lastCallAt = null) =>
        new(id, $"Operator {id}", "201", insuranceId, isOnline, isBusy, lastCallAt);

    private static DateTime Utc(int year, int month, int day) =>
        new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
}
