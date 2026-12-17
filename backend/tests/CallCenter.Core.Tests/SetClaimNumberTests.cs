using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class SetClaimNumberTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private static async Task<(CallCenterDbContext Db, CaseFile Case)> SeedAsync(
        CaseOutcome? outcome = CaseOutcome.Channeled,
        ClaimStatus claimStatus = ClaimStatus.NotOpen)
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"claim-{Guid.NewGuid()}")
            .Options);

        var insurance = new Insurance { Code = "AXA", Name = "AXA" };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = insurance,
            IsActive = true,
        };

        db.AddRange(insurance, op);
        await db.SaveChangesAsync();

        var caseFile = new CaseFile
        {
            ExternalRef = "AXA-TEST-CLAIM",
            InsuranceId = insurance.Id,
            FirstName = "Mario",
            LastName = "Bianchi",
            Phone = "+393330000001",
            Status = CaseStatus.InProgress,
            State = CaseState.Channeled,
            Outcome = outcome,
            ClaimStatus = claimStatus,
            AssignedOperatorId = op.Id,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.Add(caseFile);
        await db.SaveChangesAsync();

        return (db, caseFile);
    }

    private static CaseDto Result(IResult result)
    {
        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<CaseDto>>(result);
        return Assert.IsType<CaseDto>(ok.Value);
    }

    [Fact]
    public async Task Opens_the_claim_for_a_channeled_case()
    {
        var (db, caseFile) = await SeedAsync();

        var result = await SetClaimNumber.Handle(
            caseFile.Id,
            new SetClaimNumberRequest("SN-000123"),
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("Open", dto.ClaimStatus);
        Assert.Equal("SN-000123", dto.ClaimNumber);
        Assert.Equal("Sinistro aperto", dto.OutcomeSubstate);
    }

    [Fact]
    public async Task Rejects_a_non_channeled_case()
    {
        var (db, caseFile) = await SeedAsync(outcome: CaseOutcome.NotChanneled);

        var result = await SetClaimNumber.Handle(
            caseFile.Id,
            new SetClaimNumberRequest("SN-000123"),
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Rejects_an_empty_claim_number()
    {
        var (db, caseFile) = await SeedAsync();

        var result = await SetClaimNumber.Handle(
            caseFile.Id,
            new SetClaimNumberRequest("  "),
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Rejects_a_claim_that_is_already_open()
    {
        var (db, caseFile) = await SeedAsync(claimStatus: ClaimStatus.Open);

        var result = await SetClaimNumber.Handle(
            caseFile.Id,
            new SetClaimNumberRequest("SN-000999"),
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
