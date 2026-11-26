using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Insurances.Domain;
using CallCenter.Api.Features.Settings;
using CallCenter.Api.Features.Settings.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Tests;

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
            db, new TestUser("dev-operator"), CancellationToken.None);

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

        var result = await SettingsEndpoints.Update(
            new UpdateSettingsRequest(
                true, 8, 19, "Europe/Rome", 7, 15,
                [new InsuranceContactUpdate(insuranceId, " 800 123 456 ")]),
            db,
            new TestUser("dev-operator"),
            CancellationToken.None);

        var dto = Result(result);
        Assert.Equal(8, dto.CallWindowStartHour);
        Assert.Equal(19, dto.CallWindowEndHour);
        Assert.Equal(7, dto.DefaultMaxAttempts);
        Assert.Equal(15, dto.CallbackReminderMinutes);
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
            CancellationToken.None);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
