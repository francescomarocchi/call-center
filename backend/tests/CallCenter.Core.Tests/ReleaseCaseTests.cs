using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class ReleaseCaseTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private static async Task<(CallCenterDbContext Db, Operator Operator, CaseFile Case)> SeedAsync(
        CallLifecycle? callStatus = null)
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"release-{Guid.NewGuid()}")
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
            ExternalRef = "AXA-TEST-1",
            InsuranceId = insurance.Id,
            FirstName = "Mario",
            LastName = "Bianchi",
            Phone = "+393330000001",
            Status = CaseStatus.InProgress,
            State = CaseState.ToCallBack,
            AssignedOperatorId = op.Id,
            LockedByOperatorId = op.Id,
            LockedAtUtc = DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.Add(caseFile);
        await db.SaveChangesAsync();

        if (callStatus is not null)
        {
            var now = DateTime.UtcNow;
            db.Add(new CallRecord
            {
                CaseId = caseFile.Id,
                InsuranceId = insurance.Id,
                OperatorId = op.Id,
                Direction = CallDirection.Outbound,
                Status = callStatus.Value,
                Phone = caseFile.Phone,
                Extension = "201",
                StartedAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }

        return (db, op, caseFile);
    }

    [Fact]
    public async Task Release_clears_the_lock_when_no_call_is_live()
    {
        var (db, _, caseFile) = await SeedAsync();

        var result = await ReleaseCase.Handle(
            caseFile.Id,
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<CaseDto>>(result);
        var dto = Assert.IsType<CaseDto>(ok.Value);
        Assert.Null(dto.LockedByOperatorId);
        Assert.Null(dto.LockedByOperatorName);

        var stored = await db.Cases.SingleAsync(x => x.Id == caseFile.Id);
        Assert.Null(stored.LockedByOperatorId);
        Assert.Null(stored.LockedAtUtc);
    }

    [Fact]
    public async Task Release_is_rejected_while_the_case_has_a_live_call()
    {
        var (db, _, caseFile) = await SeedAsync(CallLifecycle.Active);

        var result = await ReleaseCase.Handle(
            caseFile.Id,
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status409Conflict,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);

        var stored = await db.Cases.SingleAsync(x => x.Id == caseFile.Id);
        Assert.Equal(caseFile.Id, stored.Id);
        Assert.NotNull(stored.LockedByOperatorId);
    }
}
