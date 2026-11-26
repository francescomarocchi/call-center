using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Settings.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Settings;

public sealed record SettingsInsuranceDto(int Id, string Code, string Name, string? ContactPhone);

public sealed record SettingsResponse(
    bool CallWindowEnabled,
    int CallWindowStartHour,
    int CallWindowEndHour,
    string CallWindowTimeZone,
    int DefaultMaxAttempts,
    int CallbackReminderMinutes,
    IReadOnlyList<SettingsInsuranceDto> Insurances,
    DateTime UpdatedAtUtc,
    string? UpdatedByName);

public sealed record InsuranceContactUpdate(int Id, string? ContactPhone);

public sealed record UpdateSettingsRequest(
    bool? CallWindowEnabled,
    int? CallWindowStartHour,
    int? CallWindowEndHour,
    string? CallWindowTimeZone,
    int? DefaultMaxAttempts,
    int? CallbackReminderMinutes,
    List<InsuranceContactUpdate>? Insurances);

/// <summary>
/// Runtime application settings. There is no role model yet, so any
/// authenticated operator can read and write; the screen says it will be
/// admin-only in production.
/// </summary>
public static class SettingsEndpoints
{
    public static async Task<IResult> Get(
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        return Results.Ok(await BuildResponseAsync(db, ct));
    }

    public static async Task<IResult> Update(
        UpdateSettingsRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var settings = await db.AppSettings
            .SingleOrDefaultAsync(x => x.Id == AppSettings.SingletonId, ct);

        if (settings is null)
        {
            settings = new AppSettings
            {
                Id = AppSettings.SingletonId,
                UpdatedAtUtc = DateTime.UtcNow,
            };
            db.AppSettings.Add(settings);
        }

        var errors = new Dictionary<string, string[]>();

        var start = request.CallWindowStartHour ?? settings.CallWindowStartHour;
        var end = request.CallWindowEndHour ?? settings.CallWindowEndHour;
        if (start is < 0 or > 24)
        {
            errors["callWindowStartHour"] = ["Start hour must be between 0 and 24."];
        }
        if (end is < 0 or > 24)
        {
            errors["callWindowEndHour"] = ["End hour must be between 0 and 24."];
        }
        if (start >= end)
        {
            errors["callWindowEndHour"] = ["The end hour must be after the start hour."];
        }

        var timeZone = request.CallWindowTimeZone?.Trim();
        if (timeZone is { Length: > 0 })
        {
            try
            {
                TimeZoneInfo.FindSystemTimeZoneById(timeZone);
            }
            catch (TimeZoneNotFoundException)
            {
                errors["callWindowTimeZone"] = ["Unknown IANA time zone."];
            }
            catch (InvalidTimeZoneException)
            {
                errors["callWindowTimeZone"] = ["Invalid time zone."];
            }
        }

        var maxAttempts = request.DefaultMaxAttempts ?? settings.DefaultMaxAttempts;
        if (maxAttempts is < 1 or > 20)
        {
            errors["defaultMaxAttempts"] = ["Max attempts must be between 1 and 20."];
        }

        var reminderMinutes = request.CallbackReminderMinutes ?? settings.CallbackReminderMinutes;
        if (reminderMinutes is < 0 or > 120)
        {
            errors["callbackReminderMinutes"] = ["Reminder must be between 0 and 120 minutes."];
        }

        var updates = request.Insurances ?? [];
        var insuranceIds = updates.Select(x => x.Id).Distinct().ToList();
        var insurances = await db.Insurances
            .Where(x => insuranceIds.Contains(x.Id))
            .ToListAsync(ct);

        if (insurances.Count != insuranceIds.Count)
        {
            errors["insurances"] = ["One or more companies do not exist."];
        }

        foreach (var update in updates)
        {
            if (update.ContactPhone is { Length: > 32 })
            {
                errors["insurances"] = ["A company phone number cannot exceed 32 characters."];
                break;
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (request.CallWindowEnabled is not null)
        {
            settings.CallWindowEnabled = request.CallWindowEnabled.Value;
        }
        settings.CallWindowStartHour = start;
        settings.CallWindowEndHour = end;
        if (!string.IsNullOrWhiteSpace(timeZone))
        {
            settings.CallWindowTimeZone = timeZone;
        }
        settings.DefaultMaxAttempts = maxAttempts;
        settings.CallbackReminderMinutes = reminderMinutes;
        settings.UpdatedAtUtc = DateTime.UtcNow;
        settings.UpdatedByOperatorId = op.Id;

        foreach (var update in updates)
        {
            var insurance = insurances.Single(x => x.Id == update.Id);
            var phone = update.ContactPhone?.Trim();
            insurance.ContactPhone = string.IsNullOrWhiteSpace(phone) ? null : phone;
        }

        await db.SaveChangesAsync(ct);

        return Results.Ok(await BuildResponseAsync(db, ct));
    }

    private static async Task<SettingsResponse> BuildResponseAsync(
        CallCenterDbContext db,
        CancellationToken ct)
    {
        var settings = await db.AppSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == AppSettings.SingletonId, ct);

        var insurances = await db.Insurances
            .AsNoTracking()
            .OrderBy(x => x.Code)
            .Select(x => new SettingsInsuranceDto(x.Id, x.Code, x.Name, x.ContactPhone))
            .ToListAsync(ct);

        string? updatedByName = null;
        if (settings?.UpdatedByOperatorId is not null)
        {
            updatedByName = await db.Operators
                .AsNoTracking()
                .Where(x => x.Id == settings.UpdatedByOperatorId)
                .Select(x => x.DisplayName)
                .FirstOrDefaultAsync(ct);
        }

        return new SettingsResponse(
            settings?.CallWindowEnabled ?? true,
            settings?.CallWindowStartHour ?? 9,
            settings?.CallWindowEndHour ?? 20,
            settings?.CallWindowTimeZone ?? "Europe/Rome",
            settings?.DefaultMaxAttempts ?? 5,
            settings?.CallbackReminderMinutes ?? 5,
            insurances,
            settings?.UpdatedAtUtc ?? DateTime.UtcNow,
            updatedByName);
    }
}
