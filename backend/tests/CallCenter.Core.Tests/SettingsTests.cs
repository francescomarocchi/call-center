using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Settings;
using CallCenter.Core.Features.Settings.Domain;
using CallCenter.Core.Features.Settings.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class SettingsTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private static async Task<CallCenterDbContext> SeedAsync()
    {
        var db = new CallCenterDbContext(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"settings-{Guid.NewGuid()}")
            .Options);

        var insurance = new Insurance
        {
            Code = "AXA",
            Name = "AXA Assicurazioni",
            ContactPhone = "800 000 000",
        };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = insurance,
            IsActive = true,
        };
        var settings = new AppSettings
        {
            Id = AppSettings.SingletonId,
            CallWindowEnabled = true,
            CallWindowStartHour = 9,
            CallWindowEndHour = 20,
            CallWindowTimeZone = "Europe/Rome",
            DefaultMaxAttempts = 5,
            CallbackReminderMinutes = 5,
            CallbackWarningMinutes = 60,
            CallbackUrgentMinutes = 10,
            CallbackBannerRefreshSeconds = 60,
            CallbackReminderRefreshSeconds = 60,
            AgendaRefreshSeconds = 30,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.AddRange(insurance, op, settings);
        await db.SaveChangesAsync();
        return db;
    }

    private static SettingsResponse Result(IResult result)
    {
        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<SettingsResponse>>(result);
        return Assert.IsType<SettingsResponse>(ok.Value);
    }

    [Fact]
    public async Task Get_returns_settings_and_company_contacts()
    {
        var db = await SeedAsync();

        var result = await SettingsEndpoints.Get(
            db,
            new TestUser("dev-operator"),
            new RuntimeSettings(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal(9, dto.CallWindowStartHour);
        Assert.Equal(20, dto.CallWindowEndHour);
        Assert.Single(dto.Insurances);
        Assert.Equal("800 000 000", dto.Insurances[0].ContactPhone);
    }

    [Fact]
    public async Task Update_saves_window_reminder_attempts_and_phone()
    {
        var db = await SeedAsync();
        var insuranceId = await db.Insurances.Select(x => x.Id).SingleAsync();
        var runtime = new RuntimeSettings(new InMemorySharedStateStore());

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(
                true, 8, 19, "Europe/Rome", 7, 15,
                [new InsuranceContactUpdate(insuranceId, " 800 123 456 ")],
                90, 5, 45, 50, 20, 48, 8, 50, 400, 3, 25, 300, 180),
            db,
            new TestUser("dev-operator"),
            runtime,
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal(8, dto.CallWindowStartHour);
        Assert.Equal(19, dto.CallWindowEndHour);
        Assert.Equal(7, dto.DefaultMaxAttempts);
        Assert.Equal(15, dto.CallbackReminderMinutes);
        Assert.Equal(90, dto.CallbackWarningMinutes);
        Assert.Equal(5, dto.CallbackUrgentMinutes);
        Assert.Equal(45, dto.CallbackBannerRefreshSeconds);
        Assert.Equal(50, dto.CallbackReminderRefreshSeconds);
        Assert.Equal(20, dto.AgendaRefreshSeconds);
        Assert.Equal(48, dto.CallbackListHorizonHours);
        Assert.Equal(8, dto.CallbackListLimit);
        Assert.Equal(50, dto.ListPageSize);
        Assert.Equal(400, dto.ListMaxPageSize);
        Assert.Equal(3, dto.CaseSearchMinChars);
        Assert.Equal(25, dto.CaseSearchLimit);
        Assert.Equal(300, dto.CaseNotesLimit);
        Assert.Equal(180, dto.WrapUpSeconds);
        Assert.Equal(180, await runtime.GetWrapUpSecondsAsync(CancellationToken.None));
        Assert.Equal("800 123 456", dto.Insurances[0].ContactPhone);
        Assert.Equal("Giulia Ferri", dto.UpdatedByName);
    }

    [Fact]
    public async Task Update_rejects_an_inverted_window()
    {
        var db = await SeedAsync();

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(true, 20, 9, "Europe/Rome", null, null, null),
            db,
            new TestUser("dev-operator"),
            new RuntimeSettings(new InMemorySharedStateStore()),
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Update_rejects_urgent_threshold_above_warning_threshold()
    {
        var db = await SeedAsync();

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(
                true, 9, 20, "Europe/Rome", null, null, null, 30, 45),
            db,
            new TestUser("dev-operator"),
            new RuntimeSettings(new InMemorySharedStateStore()),
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Update_rejects_a_negative_wrap_up_time()
    {
        var db = await SeedAsync();

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(
                true, 9, 20, "Europe/Rome", null, null, null, WrapUpSeconds: -1),
            db,
            new TestUser("dev-operator"),
            new RuntimeSettings(new InMemorySharedStateStore()),
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Update_saves_workshop_max_distance()
    {
        var db = await SeedAsync();

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(
                true, 9, 20, "Europe/Rome", null, null, null,
                WorkshopMaxDistanceKm: 35),
            db,
            new TestUser("dev-operator"),
            new RuntimeSettings(new InMemorySharedStateStore()),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal(35, dto.WorkshopMaxDistanceKm);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task Update_rejects_workshop_max_distance_out_of_range(int value)
    {
        var db = await SeedAsync();

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(
                true, 9, 20, "Europe/Rome", null, null, null,
                WorkshopMaxDistanceKm: value),
            db,
            new TestUser("dev-operator"),
            new RuntimeSettings(new InMemorySharedStateStore()),
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Update_rejects_an_unknown_time_zone()
    {
        var db = await SeedAsync();

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(true, 9, 20, "Mars/Olympus", null, null, null),
            db,
            new TestUser("dev-operator"),
            new RuntimeSettings(new InMemorySharedStateStore()),
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
