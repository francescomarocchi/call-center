using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Cases;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Insurances.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Tests;

public sealed class QueueOrderingTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private static async Task<(CallCenterDbContext Db, Insurance Insurance, Operator Operator)> SeedBaseAsync()
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"queue-{Guid.NewGuid()}")
            .Options);

        var insurance = new Insurance { Code = "AXA", Name = "AXA" };
        var other = new Insurance { Code = "GENERALI", Name = "Generali" };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = insurance,
            IsActive = true,
        };
        db.AddRange(insurance, other, op);
        await db.SaveChangesAsync();
        return (db, insurance, op);
    }

    private static CaseFile Case(
        string reference,
        Insurance insurance,
        string lastName,
        CasePriority priority,
        DateTime? callbackAtUtc = null,
        CaseOutcome? outcome = null,
        ClaimStatus claimStatus = ClaimStatus.NotOpen,
        string? claimNumber = null) => new()
    {
        ExternalRef = reference,
        InsuranceId = insurance.Id,
        FirstName = "Test",
        LastName = lastName,
        Phone = "+393330000000",
        Priority = priority,
        Status = CaseStatus.InProgress,
        State = outcome is null ? CaseState.ToCallBack : CaseState.Channeled,
        Outcome = outcome,
        ClaimStatus = claimStatus,
        ClaimNumber = claimNumber,
        Callbacks = callbackAtUtc is null
            ? []
            : [new CaseCallback
            {
                Kind = CallbackKind.Agreed,
                CallbackAtUtc = callbackAtUtc.Value,
                CreatedAtUtc = DateTime.UtcNow,
            }],
        AttemptCount = 1,
        MaxAttempts = 5,
        CreatedAtUtc = DateTime.UtcNow,
        UpdatedAtUtc = DateTime.UtcNow,
    };

    private static List<CaseDto> Cases(IResult result)
    {
        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<List<CaseDto>>>(result);
        return Assert.IsType<List<CaseDto>>(ok.Value);
    }

    [Fact]
    public async Task Work_queue_puts_due_callbacks_first_then_priority()
    {
        var (db, insurance, _) = await SeedBaseAsync();
        var now = DateTime.UtcNow;
        db.Cases.AddRange(
            Case("A-HIGH", insurance, "High", CasePriority.High),
            Case("B-CALLBACK", insurance, "Callback", CasePriority.Normal, now.AddMinutes(-5)),
            Case("C-LOW", insurance, "Low", CasePriority.Low));
        await db.SaveChangesAsync();

        var result = await ListCases.Handle(
            db, new TestUser("dev-operator"), null, null, null, "all", 100, CancellationToken.None);

        var items = Cases(result);
        Assert.Equal(new[] { "B-CALLBACK", "A-HIGH", "C-LOW" }, items.Select(x => x.ExternalRef));
    }

    [Fact]
    public async Task Decided_and_other_company_cases_stay_out_of_the_work_queue()
    {
        var (db, insurance, _) = await SeedBaseAsync();
        var generali = await db.Insurances.SingleAsync(x => x.Code == "GENERALI");
        db.Cases.AddRange(
            Case("AXA-OPEN", insurance, "Open", CasePriority.High),
            Case("AXA-DECIDED", insurance, "Decided", CasePriority.High, outcome: CaseOutcome.Channeled),
            Case("GEN-OPEN", generali, "Other", CasePriority.High));
        await db.SaveChangesAsync();

        var result = await ListCases.Handle(
            db, new TestUser("dev-operator"), null, null, null, "all", 100, CancellationToken.None);

        var items = Cases(result);
        Assert.Single(items);
        Assert.Equal("AXA-OPEN", items[0].ExternalRef);
    }

    [Fact]
    public async Task Waiting_claim_filter_returns_only_channeled_unopened_cases()
    {
        var (db, insurance, _) = await SeedBaseAsync();
        db.Cases.AddRange(
            Case("AXA-WAITING", insurance, "Waiting", CasePriority.Normal, outcome: CaseOutcome.Channeled),
            Case("AXA-OPEN-CLAIM", insurance, "Open", CasePriority.Normal, outcome: CaseOutcome.Channeled, claimStatus: ClaimStatus.Open, claimNumber: "SN-1"),
            Case("AXA-TO-CALL", insurance, "Call", CasePriority.Normal));
        await db.SaveChangesAsync();

        var result = await ListCases.Handle(
            db, new TestUser("dev-operator"), null, null, null, "waiting-claim", 100, CancellationToken.None);

        var items = Cases(result);
        Assert.Single(items);
        Assert.Equal("AXA-WAITING", items[0].ExternalRef);
    }

    [Fact]
    public async Task Closed_filter_includes_channeled_cases_waiting_for_claim()
    {
        var (db, insurance, _) = await SeedBaseAsync();

        var channeled = Case(
            "AXA-CHANNELED", insurance, "Channeled", CasePriority.Normal,
            outcome: CaseOutcome.Channeled);
        var closed = Case(
            "AXA-CLOSED", insurance, "Closed", CasePriority.Normal,
            outcome: CaseOutcome.NotChanneled);
        closed.Status = CaseStatus.Closed;
        var open = Case("AXA-OPEN", insurance, "Open", CasePriority.Normal);

        db.Cases.AddRange(channeled, closed, open);
        await db.SaveChangesAsync();

        var result = await ListCases.Handle(
            db, new TestUser("dev-operator"), null, null, null, "closed", 100, CancellationToken.None);

        var items = Cases(result);
        Assert.Equal(
            new[] { "AXA-CHANNELED", "AXA-CLOSED" },
            items.Select(x => x.ExternalRef).OrderBy(x => x));
    }

    [Fact]
    public async Task Callbacks_follow_the_case_and_only_the_active_entry_is_listed()
    {
        var (db, insurance, _) = await SeedBaseAsync();
        var other = new Operator
        {
            CognitoSub = "seed-giulia-b",
            DisplayName = "Giulia B.",
            InsuranceId = insurance.Id,
            IsActive = true,
        };
        db.Operators.Add(other);
        await db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        var inherited = Case("AXA-INHERITED", insurance, "Inherited", CasePriority.Normal);
        inherited.AssignedOperatorId = other.Id;
        inherited.Callbacks.Add(new CaseCallback
        {
            Kind = CallbackKind.Mine,
            CallbackAtUtc = now.AddMinutes(10),
            CreatedByOperatorId = other.Id,
            CreatedAtUtc = now,
        });

        var superseded = Case("AXA-OLD", insurance, "Old", CasePriority.Normal);
        superseded.Callbacks.Add(new CaseCallback
        {
            Kind = CallbackKind.Mine,
            CallbackAtUtc = now.AddMinutes(20),
            CreatedByOperatorId = other.Id,
            CreatedAtUtc = now.AddMinutes(-10),
            SupersededAtUtc = now,
        });

        db.Cases.AddRange(inherited, superseded);
        await db.SaveChangesAsync();

        var result = await ListCallbacks.Handle(
            db, new TestUser("dev-operator"), CancellationToken.None);

        var items = Cases(result);
        Assert.Single(items);
        Assert.Equal("AXA-INHERITED", items[0].ExternalRef);
        Assert.Equal("Mine", items[0].CallbackKind);
    }

    [Fact]
    public async Task Agenda_lists_all_active_callbacks_in_due_order()
    {
        var (db, insurance, _) = await SeedBaseAsync();
        var now = DateTime.UtcNow;

        var later = Case("AXA-LATER", insurance, "Later", CasePriority.Normal);
        later.Callbacks.Add(new CaseCallback
        {
            Kind = CallbackKind.Agreed,
            CallbackAtUtc = now.AddHours(2),
            CreatedAtUtc = now,
        });

        var sooner = Case("AXA-SOON", insurance, "Soon", CasePriority.Normal);
        sooner.Callbacks.Add(new CaseCallback
        {
            Kind = CallbackKind.Mine,
            CallbackAtUtc = now.AddMinutes(10),
            CreatedAtUtc = now,
        });

        var decided = Case(
            "AXA-DECIDED", insurance, "Decided", CasePriority.Normal, outcome: CaseOutcome.NotChanneled);
        decided.Callbacks.Add(new CaseCallback
        {
            Kind = CallbackKind.Agreed,
            CallbackAtUtc = now.AddMinutes(30),
            CreatedAtUtc = now,
        });

        db.Cases.AddRange(later, sooner, decided);
        await db.SaveChangesAsync();

        var result = await ListAgenda.Handle(
            db, new TestUser("dev-operator"), CancellationToken.None);

        var items = Cases(result);
        Assert.Equal(new[] { "AXA-SOON", "AXA-LATER" }, items.Select(x => x.ExternalRef));
    }

    [Fact]
    public async Task Next_case_locks_the_most_urgent_assignable_case()
    {
        var (db, insurance, op) = await SeedBaseAsync();
        var other = new Operator
        {
            CognitoSub = "seed-giulia-b",
            DisplayName = "Giulia B.",
            InsuranceId = insurance.Id,
            IsActive = true,
        };
        db.Operators.Add(other);
        await db.SaveChangesAsync();

        db.Cases.AddRange(
            Case("AXA-HIGH", insurance, "High", CasePriority.High),
            Case("AXA-LOW", insurance, "Low", CasePriority.Low),
            Case("AXA-BLOCKED", insurance, "Blocked", CasePriority.High));
        await db.SaveChangesAsync();
        var blocked = await db.Cases.SingleAsync(x => x.ExternalRef == "AXA-BLOCKED");
        blocked.LockedByOperatorId = other.Id;
        await db.SaveChangesAsync();

        var result = await NextCase.Handle(db, new TestUser("dev-operator"), CancellationToken.None);

        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<CaseDto>>(result);
        var dto = Assert.IsType<CaseDto>(ok.Value);
        Assert.Equal("AXA-HIGH", dto.ExternalRef);
        Assert.Equal("Giulia Ferri", dto.LockedByOperatorName);
        Assert.Equal(op.Id, dto.LockedByOperatorId);
    }
}
