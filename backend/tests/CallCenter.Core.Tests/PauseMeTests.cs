using CallCenter.Core.Features.Auth;
using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.Realtime;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class PauseMeTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private sealed class FakeQueueStatus : IQueueStatusService
    {
        public List<(string Extension, bool LoggedIn)> Calls { get; } = [];

        public Task<bool> SetQueueStatusAsync(
            string extension,
            bool loggedIn,
            CancellationToken ct)
        {
            Calls.Add((extension, loggedIn));
            return Task.FromResult(true);
        }
    }

    private static async Task<(CallCenterDbContext Db, Operator Operator)> SeedAsync()
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"pause-{Guid.NewGuid()}")
            .Options);

        var insurance = new Insurance
        {
            Code = "AXA",
            Name = "AXA Assicurazioni",
        };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = insurance,
            IsActive = true,
        };
        op.Extensions.Add(new OperatorExtension
        {
            Extension = "201",
            ValidFromUtc = DateTime.UtcNow,
        });

        db.AddRange(insurance, op);
        await db.SaveChangesAsync();
        return (db, op);
    }

    [Fact]
    public async Task Pause_sets_the_flag_and_logs_the_queue_out()
    {
        var (db, op) = await SeedAsync();
        var queue = new FakeQueueStatus();

        var result = await PauseMe.Handle(
            new PauseRequest(true),
            db,
            new TestUser("dev-operator"),
            queue,
            new RealtimeConnections(),
            CancellationToken.None);

        var ok = Assert.IsType<Ok<PauseResponse>>(result);
        Assert.True(ok.Value!.Me.IsPaused);
        Assert.NotNull(ok.Value.Me.PausedAtUtc);
        Assert.True(ok.Value.QueueStatusUpdated);
        Assert.True(op.IsPaused);
        Assert.Equal(("201", false), queue.Calls.Single());
    }

    [Fact]
    public async Task Resume_clears_the_flag_and_logs_the_queue_back_in()
    {
        var (db, op) = await SeedAsync();
        var queue = new FakeQueueStatus();

        await PauseMe.Handle(
            new PauseRequest(true),
            db,
            new TestUser("dev-operator"),
            queue,
            new RealtimeConnections(),
            CancellationToken.None);

        var result = await PauseMe.Handle(
            new PauseRequest(false),
            db,
            new TestUser("dev-operator"),
            queue,
            new RealtimeConnections(),
            CancellationToken.None);

        var ok = Assert.IsType<Ok<PauseResponse>>(result);
        Assert.False(ok.Value!.Me.IsPaused);
        Assert.Null(ok.Value.Me.PausedAtUtc);
        Assert.False(op.IsPaused);
        Assert.Equal(("201", false), queue.Calls[0]);
        Assert.Equal(("201", true), queue.Calls[1]);
    }
}
