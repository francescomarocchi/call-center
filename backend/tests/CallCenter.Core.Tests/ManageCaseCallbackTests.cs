using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class ManageCaseCallbackTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private static async Task<(CallCenterDbContext Db, CaseFile Case, CaseCallback Callback)> SeedAsync()
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"callback-{Guid.NewGuid()}")
            .Options);

        var insurance = new Insurance { Code = "AXA", Name = "AXA" };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = insurance,
            IsActive = true,
        };
        var now = DateTime.UtcNow;
        var caseFile = new CaseFile
        {
            ExternalRef = "AXA-TEST-CALLBACK",
            Insurance = insurance,
            FirstName = "Mario",
            LastName = "Bianchi",
            Phone = "+393330000001",
            Status = CaseStatus.InProgress,
            State = CaseState.ToCallBack,
            AssignedOperatorId = op.Id,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        db.AddRange(insurance, op, caseFile);
        await db.SaveChangesAsync();

        var callback = new CaseCallback
        {
            CaseId = caseFile.Id,
            CreatedByOperatorId = op.Id,
            Kind = CallbackKind.Agreed,
            CallbackAtUtc = now.AddHours(2),
            Note = "Original",
            CreatedAtUtc = now,
        };
        db.CaseCallbacks.Add(callback);
        await db.SaveChangesAsync();

        return (db, caseFile, callback);
    }

    [Fact]
    public async Task Update_supersedes_the_old_entry_and_creates_a_new_one()
    {
        var (db, caseFile, callback) = await SeedAsync();
        var when = DateTime.UtcNow.AddHours(4);

        var result = await ManageCaseCallback.Update(
            caseFile.Id,
            callback.Id,
            new UpdateCaseCallbackRequest("Mine", when, "  Edited note  "),
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<CaseDto>>(result);
        var dto = Assert.IsType<CaseDto>(ok.Value);
        Assert.Equal("Mine", dto.CallbackKind);
        Assert.Equal("Edited note", dto.CallbackNote);
        Assert.NotNull(dto.CallbackId);
        Assert.NotEqual(callback.Id, dto.CallbackId);

        var history = await db.CaseCallbacks
            .Where(x => x.CaseId == caseFile.Id)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.NotNull(history[0].SupersededAtUtc);
        Assert.Null(history[1].SupersededAtUtc);
        Assert.Equal("Mine", history[1].Kind.ToString());
    }

    [Fact]
    public async Task Delete_logically_removes_the_active_callback()
    {
        var (db, caseFile, callback) = await SeedAsync();

        var result = await ManageCaseCallback.Delete(
            caseFile.Id,
            callback.Id,
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NoContent>(result);

        var stored = await db.CaseCallbacks.SingleAsync(x => x.Id == callback.Id);
        Assert.NotNull(stored.DeletedAtUtc);
        Assert.Equal((await db.Operators.SingleAsync()).Id, stored.DeletedByOperatorId);
    }
}
