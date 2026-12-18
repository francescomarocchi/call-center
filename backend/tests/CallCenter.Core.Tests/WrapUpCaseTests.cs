using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class WrapUpCaseTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private static async Task<(CallCenterDbContext Db, Operator Operator, CaseFile Case)> SeedAsync(
        int attemptCount = 0,
        int? lockedByOperatorId = null)
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"wrapup-{Guid.NewGuid()}")
            .Options);

        var insurance = new Insurance { Code = "AXA", Name = "AXA" };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = insurance,
            IsActive = true,
        };
        var caseFile = new CaseFile
        {
            ExternalRef = "AXA-TEST-1",
            Insurance = insurance,
            FirstName = "Mario",
            LastName = "Bianchi",
            Phone = "+393330000001",
            Priority = CasePriority.High,
            Status = CaseStatus.InProgress,
            State = CaseState.ToCallBack,
            AttemptCount = attemptCount,
            AssignedOperatorId = op.Id,
            LockedByOperatorId = lockedByOperatorId,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };

        db.AddRange(insurance, op, caseFile);
        await db.SaveChangesAsync();
        return (db, op, caseFile);
    }

    private static async Task StageAppointmentAsync(CallCenterDbContext db, CaseFile caseFile)
    {
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(10);
        var end = start.AddHours(1);
        var shop = new Carbodyshop
        {
            Name = "Carrozzeria Test",
            Street = "Via Test",
            City = "Torino",
            Country = "Italia",
            Latitude = 45.07,
            Longitude = 7.68,
            IsActive = true,
            GeocodingStatus = GeocodingStatuses.Success,
            SlotsJson = System.Text.Json.JsonSerializer.Serialize(
                new
                {
                    openingHours = new { },
                    slots = new[]
                    {
                        new { key = "slot-1", startUtc = start, endUtc = end },
                    },
                }),
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        shop.Insurances.Add(new CarbodyshopInsurance
        {
            Carbodyshop = shop,
            InsuranceId = caseFile.InsuranceId,
        });
        db.Carbodyshops.Add(shop);
        await db.SaveChangesAsync();

        caseFile.CarbodyshopId = shop.Id;
        caseFile.WorkshopName = shop.Name;
        caseFile.WorkshopDistanceKm = 4;
        caseFile.WorkshopDurationMinutes = 12;
        caseFile.AppointmentStartUtc = start;
        caseFile.AppointmentEndUtc = end;
        caseFile.AppointmentSlotKey = "slot-1";
        caseFile.AppointmentAtUtc = start;
        await db.SaveChangesAsync();
    }

    private static WrapUpRequest Request(
        string summary,
        string? outcome = null,
        string? substate = null,
        DateTime? callbackAtUtc = null,
        string? claimNumber = null,
        string? reason = null,
        string? callbackNote = null) =>
        new(summary, null, reason, outcome, substate, callbackAtUtc, null, claimNumber, null, callbackNote);

    private static CaseDto Result(IResult result)
    {
        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<CaseDto>>(result);
        return Assert.IsType<CaseDto>(ok.Value);
    }

    [Fact]
    public async Task CallbackAgreed_keeps_case_open_and_sets_agreed_callback()
    {
        var (db, op, caseFile) = await SeedAsync();
        caseFile.LockedByOperatorId = op.Id;
        await db.SaveChangesAsync();
        var when = DateTime.UtcNow.AddHours(2);

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("CallbackAgreed", callbackAtUtc: when),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("ToCallBack", dto.State);
        Assert.Equal("Agreed", dto.CallbackKind);
        Assert.Null(dto.Outcome);
        Assert.Equal(1, dto.AttemptCount);
        Assert.Null(dto.LockedByOperatorId);
    }

    [Fact]
    public async Task New_callback_supersedes_the_previous_one_but_keeps_history()
    {
        var (db, op, caseFile) = await SeedAsync();
        caseFile.LockedByOperatorId = op.Id;
        await db.SaveChangesAsync();
        var first = DateTime.UtcNow.AddHours(2);
        var second = DateTime.UtcNow.AddHours(4);

        await WrapUpCase.Handle(
            caseFile.Id,
            Request("NotReached", reason: "NoAnswer", callbackAtUtc: first, callbackNote: "Try after lunch"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);
        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("CallbackAgreed", callbackAtUtc: second, callbackNote: "Customer asked for 16:00"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("Agreed", dto.CallbackKind);
        Assert.Equal(second, dto.CallbackAtUtc);
        Assert.Equal("Customer asked for 16:00", dto.CallbackNote);

        var history = await db.CaseCallbacks
            .Where(x => x.CaseId == caseFile.Id)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.Equal("Mine", history[0].Kind.ToString());
        Assert.Equal("Try after lunch", history[0].Note);
        Assert.NotNull(history[0].SupersededAtUtc);
        Assert.Equal("Agreed", history[1].Kind.ToString());
        Assert.Null(history[1].SupersededAtUtc);
    }

    [Fact]
    public async Task CallbackAgreed_requires_a_time()
    {
        var (db, _, caseFile) = await SeedAsync();

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("CallbackAgreed"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task NotReached_increments_attempts_and_stays_open()
    {
        var (db, _, caseFile) = await SeedAsync(attemptCount: 1);

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("NotReached", reason: "Busy"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("ToCallBack", dto.State);
        Assert.Equal(2, dto.AttemptCount);
        Assert.Null(dto.Outcome);
        Assert.Equal("InProgress", dto.Status);
    }

    [Fact]
    public async Task NotReached_on_last_attempt_becomes_NotChanneled()
    {
        var (db, _, caseFile) = await SeedAsync(attemptCount: 4);

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("NotReached", reason: "NoAnswer"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("NotChanneled", dto.State);
        Assert.Equal("NotChanneled", dto.Outcome);
        Assert.Equal("Tentativi esauriti", dto.OutcomeSubstate);
        Assert.Equal("Closed", dto.Status);
        Assert.Equal(5, dto.AttemptCount);
    }

    [Fact]
    public async Task Channeled_without_claim_number_closes_in_attesa_sinistro()
    {
        var (db, _, caseFile) = await SeedAsync();
        await StageAppointmentAsync(db, caseFile);

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("DecisionTaken", outcome: "Channeled"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("Channeled", dto.State);
        Assert.Equal("Channeled", dto.Outcome);
        Assert.Equal("In attesa sinistro", dto.OutcomeSubstate);
        Assert.Equal("NotOpen", dto.ClaimStatus);
        Assert.Equal("Closed", dto.Status);
        Assert.NotNull(dto.CarbodyshopId);
        Assert.Equal("slot-1", dto.AppointmentSlotKey);
        Assert.Single(await db.CarbodyshopAppointments.ToListAsync());
    }

    [Fact]
    public async Task Channeled_with_claim_number_opens_the_claim_and_closes()
    {
        var (db, _, caseFile) = await SeedAsync();
        await StageAppointmentAsync(db, caseFile);

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("DecisionTaken", outcome: "Channeled", claimNumber: "SN-000123"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("Channeled", dto.State);
        Assert.Equal("Open", dto.ClaimStatus);
        Assert.Equal("SN-000123", dto.ClaimNumber);
        Assert.Equal("Sinistro aperto", dto.OutcomeSubstate);
        Assert.Equal("Closed", dto.Status);
    }

    [Fact]
    public async Task NotChanneled_requires_a_substate_and_closes_the_case()
    {
        var (db, _, caseFile) = await SeedAsync();

        var missing = await WrapUpCase.Handle(
            caseFile.Id,
            Request("DecisionTaken", outcome: "NotChanneled"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missing).StatusCode);

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("DecisionTaken", outcome: "NotChanneled", substate: "Cliente ha rifiutato"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal("NotChanneled", dto.State);
        Assert.Equal("NotChanneled", dto.Outcome);
        Assert.Equal("Cliente ha rifiutato", dto.OutcomeSubstate);
        Assert.Equal("Closed", dto.Status);
    }

    [Fact]
    public async Task Locked_by_another_operator_returns_conflict()
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"wrapup-{Guid.NewGuid()}")
            .Options);
        var insurance = new Insurance { Code = "AXA", Name = "AXA" };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = insurance,
            IsActive = true,
        };
        var other = new Operator
        {
            CognitoSub = "seed-giulia-b",
            DisplayName = "Giulia B.",
            Insurance = insurance,
            IsActive = true,
        };
        db.AddRange(insurance, op, other);
        await db.SaveChangesAsync();

        var caseFile = new CaseFile
        {
            ExternalRef = "AXA-TEST-2",
            InsuranceId = insurance.Id,
            FirstName = "Paolo",
            LastName = "Verdi",
            Phone = "+393330000003",
            Status = CaseStatus.InProgress,
            State = CaseState.NewContact,
            AssignedOperatorId = op.Id,
            LockedByOperatorId = other.Id,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.Add(caseFile);
        await db.SaveChangesAsync();

        var result = await WrapUpCase.Handle(
            caseFile.Id,
            Request("DecisionTaken", outcome: "Channeled"),
            db,
            new TestUser("dev-operator"),
            new OperatorWorkState(new InMemorySharedStateStore()),
            CancellationToken.None);

        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
