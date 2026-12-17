using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class SearchCasesTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private static async Task<CallCenterDbContext> SeedAsync()
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"search-{Guid.NewGuid()}")
            .Options);

        var own = new Insurance { Code = "AXA", Name = "AXA" };
        var other = new Insurance { Code = "GENERALI", Name = "Generali" };
        db.AddRange(own, other);
        await db.SaveChangesAsync();

        db.Operators.Add(new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            InsuranceId = own.Id,
            IsActive = true,
        });
        db.Cases.AddRange(
            new CaseFile
            {
                ExternalRef = "AXA-1",
                InsuranceId = own.Id,
                FirstName = "Mario",
                LastName = "Bianchi",
                Phone = "+393330000001",
                Plate = "GH 789 JK",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
            },
            new CaseFile
            {
                ExternalRef = "GEN-1",
                InsuranceId = other.Id,
                FirstName = "Laura",
                LastName = "Bianchi",
                Phone = "+393330000009",
                Plate = "ZZ 999 ZZ",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
            });
        await db.SaveChangesAsync();
        return db;
    }

    private static List<CaseDto> Result(IResult result)
    {
        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<List<CaseDto>>>(result);
        return Assert.IsType<List<CaseDto>>(ok.Value);
    }

    [Fact]
    public async Task Finds_own_company_case_by_plate()
    {
        var db = await SeedAsync();

        var result = await SearchCases.Handle(
            "GH 789", db, new TestUser("dev-operator"), CancellationToken.None);

        var items = Result(result);
        Assert.Single(items);
        Assert.Equal("AXA-1", items[0].ExternalRef);
    }

    [Fact]
    public async Task Finds_own_company_case_by_surname()
    {
        var db = await SeedAsync();

        var result = await SearchCases.Handle(
            "Bianchi", db, new TestUser("dev-operator"), CancellationToken.None);

        var items = Result(result);
        Assert.Single(items);
        Assert.Equal("Mario", items[0].FirstName);
    }

    [Fact]
    public async Task Does_not_leak_other_company_cases()
    {
        var db = await SeedAsync();

        var result = await SearchCases.Handle(
            "ZZ 999", db, new TestUser("dev-operator"), CancellationToken.None);

        Assert.Empty(Result(result));
    }

    [Fact]
    public async Task Rejects_a_query_shorter_than_two_characters()
    {
        var db = await SeedAsync();

        var result = await SearchCases.Handle(
            "B", db, new TestUser("dev-operator"), CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
