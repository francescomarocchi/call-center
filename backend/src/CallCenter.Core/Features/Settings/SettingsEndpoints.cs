using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Settings.Domain;
using CallCenter.Core.Features.Settings.Infrastructure;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Settings;

public sealed record SettingsInsuranceDto(int Id, string Code, string Name, string? ContactPhone);

public sealed record SettingsResponse(
    bool CallWindowEnabled,
    int CallWindowStartHour,
    int CallWindowEndHour,
    string CallWindowTimeZone,
    int DefaultMaxAttempts,
    int WrapUpSeconds,
    int CallbackReminderMinutes,
    int CallbackWarningMinutes,
    int CallbackUrgentMinutes,
    int CallbackBannerRefreshSeconds,
    int CallbackReminderRefreshSeconds,
    int AgendaRefreshSeconds,
    int CallbackListHorizonHours,
    int CallbackListLimit,
    int ListPageSize,
    int ListMaxPageSize,
    int CaseSearchMinChars,
    int CaseSearchLimit,
    int CaseNotesLimit,
    int WorkshopMaxDistanceKm,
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
    List<InsuranceContactUpdate>? Insurances,
    int? CallbackWarningMinutes = null,
    int? CallbackUrgentMinutes = null,
    int? CallbackBannerRefreshSeconds = null,
    int? CallbackReminderRefreshSeconds = null,
    int? AgendaRefreshSeconds = null,
    int? CallbackListHorizonHours = null,
    int? CallbackListLimit = null,
    int? ListPageSize = null,
    int? ListMaxPageSize = null,
    int? CaseSearchMinChars = null,
    int? CaseSearchLimit = null,
    int? CaseNotesLimit = null,
    int? WrapUpSeconds = null,
    int? WorkshopMaxDistanceKm = null);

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
        RuntimeSettings runtime,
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

        var wrapUpSeconds = await runtime.GetWrapUpSecondsAsync(ct);
        return Results.Ok(await BuildResponseAsync(db, wrapUpSeconds, ct));
    }

    public static async Task<IResult> Update(
        UpdateSettingsRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        RuntimeSettings runtime,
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
        if (start is < AppLimits.HourMinimum or > AppLimits.HourMaximum)
        {
            errors["callWindowStartHour"] =
                [$"Start hour must be between {AppLimits.HourMinimum} and {AppLimits.HourMaximum}."];
        }
        if (end is < AppLimits.HourMinimum or > AppLimits.HourMaximum)
        {
            errors["callWindowEndHour"] =
                [$"End hour must be between {AppLimits.HourMinimum} and {AppLimits.HourMaximum}."];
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
        if (maxAttempts is < AppLimits.MaxAttemptsMinimum or > AppLimits.MaxAttemptsMaximum)
        {
            errors["defaultMaxAttempts"] =
                [$"Max attempts must be between {AppLimits.MaxAttemptsMinimum} and {AppLimits.MaxAttemptsMaximum}."];
        }

        var wrapUpSeconds = request.WrapUpSeconds ?? settings.WrapUpSeconds;
        if (wrapUpSeconds is < AppLimits.WrapUpSecondsMinimum or > AppLimits.WrapUpSecondsMaximum)
        {
            errors["wrapUpSeconds"] =
                [$"Wrap-up time must be between {AppLimits.WrapUpSecondsMinimum} and {AppLimits.WrapUpSecondsMaximum} seconds."];
        }

        var reminderMinutes = request.CallbackReminderMinutes ?? settings.CallbackReminderMinutes;
        if (reminderMinutes is < AppLimits.ReminderMinutesMinimum or > AppLimits.ReminderMinutesMaximum)
        {
            errors["callbackReminderMinutes"] =
                [$"Reminder must be between {AppLimits.ReminderMinutesMinimum} and {AppLimits.ReminderMinutesMaximum} minutes."];
        }

        var warningMinutes = request.CallbackWarningMinutes ?? settings.CallbackWarningMinutes;
        if (warningMinutes is < AppLimits.ThresholdMinutesMinimum or > AppLimits.ThresholdMinutesMaximum)
        {
            errors["callbackWarningMinutes"] =
                [$"Warning threshold must be between {AppLimits.ThresholdMinutesMinimum} and {AppLimits.ThresholdMinutesMaximum} minutes."];
        }

        var urgentMinutes = request.CallbackUrgentMinutes ?? settings.CallbackUrgentMinutes;
        if (urgentMinutes is < AppLimits.ThresholdMinutesMinimum or > AppLimits.ThresholdMinutesMaximum)
        {
            errors["callbackUrgentMinutes"] =
                [$"Urgent threshold must be between {AppLimits.ThresholdMinutesMinimum} and {AppLimits.ThresholdMinutesMaximum} minutes."];
        }
        if (urgentMinutes > warningMinutes)
        {
            errors["callbackUrgentMinutes"] =
                ["Urgent threshold cannot be greater than the warning threshold."];
        }

        var bannerRefresh = request.CallbackBannerRefreshSeconds ?? settings.CallbackBannerRefreshSeconds;
        if (bannerRefresh is < AppLimits.RefreshSecondsMinimum or > AppLimits.RefreshSecondsMaximum)
        {
            errors["callbackBannerRefreshSeconds"] =
                [$"Banner refresh must be between {AppLimits.RefreshSecondsMinimum} and {AppLimits.RefreshSecondsMaximum} seconds."];
        }

        var reminderRefresh =
            request.CallbackReminderRefreshSeconds ?? settings.CallbackReminderRefreshSeconds;
        if (reminderRefresh is < AppLimits.RefreshSecondsMinimum or > AppLimits.RefreshSecondsMaximum)
        {
            errors["callbackReminderRefreshSeconds"] =
                [$"Reminder refresh must be between {AppLimits.RefreshSecondsMinimum} and {AppLimits.RefreshSecondsMaximum} seconds."];
        }

        var agendaRefresh = request.AgendaRefreshSeconds ?? settings.AgendaRefreshSeconds;
        if (agendaRefresh is < AppLimits.RefreshSecondsMinimum or > AppLimits.RefreshSecondsMaximum)
        {
            errors["agendaRefreshSeconds"] =
                [$"Agenda refresh must be between {AppLimits.RefreshSecondsMinimum} and {AppLimits.RefreshSecondsMaximum} seconds."];
        }

        var callbackHorizon = request.CallbackListHorizonHours ?? settings.CallbackListHorizonHours;
        if (callbackHorizon is < AppLimits.CallbackHorizonHoursMinimum or > AppLimits.CallbackHorizonHoursMaximum)
        {
            errors["callbackListHorizonHours"] =
                [$"Callback horizon must be between {AppLimits.CallbackHorizonHoursMinimum} and {AppLimits.CallbackHorizonHoursMaximum} hours."];
        }

        var callbackLimit = request.CallbackListLimit ?? settings.CallbackListLimit;
        if (callbackLimit is < AppLimits.CallbackListLimitMinimum or > AppLimits.CallbackListLimitMaximum)
        {
            errors["callbackListLimit"] =
                [$"Callback limit must be between {AppLimits.CallbackListLimitMinimum} and {AppLimits.CallbackListLimitMaximum}."];
        }

        var listPageSize = request.ListPageSize ?? settings.ListPageSize;
        var listMaxPageSize = request.ListMaxPageSize ?? settings.ListMaxPageSize;
        if (listPageSize is < AppLimits.ListPageSizeMinimum or > AppLimits.ListPageSizeMaximum)
        {
            errors["listPageSize"] =
                [$"Default page size must be between {AppLimits.ListPageSizeMinimum} and {AppLimits.ListPageSizeMaximum}."];
        }
        if (listMaxPageSize is < AppLimits.ListPageSizeMinimum or > AppLimits.ListPageSizeMaximum)
        {
            errors["listMaxPageSize"] =
                [$"Maximum page size must be between {AppLimits.ListPageSizeMinimum} and {AppLimits.ListPageSizeMaximum}."];
        }
        if (listPageSize > listMaxPageSize)
        {
            errors["listPageSize"] = ["Default page size cannot exceed the maximum page size."];
        }

        var searchMinChars = request.CaseSearchMinChars ?? settings.CaseSearchMinChars;
        if (searchMinChars is < AppLimits.SearchMinCharsMinimum or > AppLimits.SearchMinCharsMaximum)
        {
            errors["caseSearchMinChars"] =
                [$"Search minimum must be between {AppLimits.SearchMinCharsMinimum} and {AppLimits.SearchMinCharsMaximum} characters."];
        }

        var searchLimit = request.CaseSearchLimit ?? settings.CaseSearchLimit;
        if (searchLimit is < AppLimits.SearchLimitMinimum or > AppLimits.SearchLimitMaximum)
        {
            errors["caseSearchLimit"] =
                [$"Search limit must be between {AppLimits.SearchLimitMinimum} and {AppLimits.SearchLimitMaximum}."];
        }

        var notesLimit = request.CaseNotesLimit ?? settings.CaseNotesLimit;
        if (notesLimit is < AppLimits.NotesLimitMinimum or > AppLimits.NotesLimitMaximum)
        {
            errors["caseNotesLimit"] =
                [$"Notes limit must be between {AppLimits.NotesLimitMinimum} and {AppLimits.NotesLimitMaximum}."];
        }

        var workshopMaxDistanceKm =
            request.WorkshopMaxDistanceKm ?? settings.WorkshopMaxDistanceKm;
        if (workshopMaxDistanceKm is < AppLimits.WorkshopMaxDistanceKmMinimum or > AppLimits.WorkshopMaxDistanceKmMaximum)
        {
            errors["workshopMaxDistanceKm"] =
                [$"Workshop max distance must be between {AppLimits.WorkshopMaxDistanceKmMinimum} and {AppLimits.WorkshopMaxDistanceKmMaximum} km."];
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
            if (update.ContactPhone is { Length: > AppLimits.MaxPhoneLength })
            {
                errors["insurances"] =
                    [$"A company phone number cannot exceed {AppLimits.MaxPhoneLength} characters."];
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
        settings.WrapUpSeconds = wrapUpSeconds;
        settings.CallbackReminderMinutes = reminderMinutes;
        settings.CallbackWarningMinutes = warningMinutes;
        settings.CallbackUrgentMinutes = urgentMinutes;
        settings.CallbackBannerRefreshSeconds = bannerRefresh;
        settings.CallbackReminderRefreshSeconds = reminderRefresh;
        settings.AgendaRefreshSeconds = agendaRefresh;
        settings.CallbackListHorizonHours = callbackHorizon;
        settings.CallbackListLimit = callbackLimit;
        settings.ListPageSize = listPageSize;
        settings.ListMaxPageSize = listMaxPageSize;
        settings.CaseSearchMinChars = searchMinChars;
        settings.CaseSearchLimit = searchLimit;
        settings.CaseNotesLimit = notesLimit;
        settings.WorkshopMaxDistanceKm = workshopMaxDistanceKm;
        settings.UpdatedAtUtc = DateTime.UtcNow;
        settings.UpdatedByOperatorId = op.Id;

        foreach (var update in updates)
        {
            var insurance = insurances.Single(x => x.Id == update.Id);
            var phone = update.ContactPhone?.Trim();
            insurance.ContactPhone = string.IsNullOrWhiteSpace(phone) ? null : phone;
        }

        await db.SaveChangesAsync(ct);
        await runtime.SetWrapUpSecondsAsync(wrapUpSeconds, ct);

        return Results.Ok(await BuildResponseAsync(db, wrapUpSeconds, ct));
    }

    private static async Task<SettingsResponse> BuildResponseAsync(
        CallCenterDbContext db,
        int defaultWrapUpSeconds,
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
            settings?.CallWindowStartHour ?? AppDefaults.CallWindowStartHour,
            settings?.CallWindowEndHour ?? AppDefaults.CallWindowEndHour,
            settings?.CallWindowTimeZone ?? AppDefaults.CallWindowTimeZone,
            settings?.DefaultMaxAttempts ?? AppDefaults.MaxAttempts,
            settings?.WrapUpSeconds ?? defaultWrapUpSeconds,
            settings?.CallbackReminderMinutes ?? AppDefaults.CallbackReminderMinutes,
            settings?.CallbackWarningMinutes ?? AppDefaults.CallbackWarningMinutes,
            settings?.CallbackUrgentMinutes ?? AppDefaults.CallbackUrgentMinutes,
            settings?.CallbackBannerRefreshSeconds ?? AppDefaults.CallbackBannerRefreshSeconds,
            settings?.CallbackReminderRefreshSeconds ?? AppDefaults.CallbackReminderRefreshSeconds,
            settings?.AgendaRefreshSeconds ?? AppDefaults.AgendaRefreshSeconds,
            settings?.CallbackListHorizonHours ?? AppDefaults.CallbackListHorizonHours,
            settings?.CallbackListLimit ?? AppDefaults.CallbackListLimit,
            settings?.ListPageSize ?? AppDefaults.ListPageSize,
            settings?.ListMaxPageSize ?? AppDefaults.ListMaxPageSize,
            settings?.CaseSearchMinChars ?? AppDefaults.CaseSearchMinChars,
            settings?.CaseSearchLimit ?? AppDefaults.CaseSearchLimit,
            settings?.CaseNotesLimit ?? AppDefaults.CaseNotesLimit,
            settings?.WorkshopMaxDistanceKm ?? AppDefaults.WorkshopMaxDistanceKm,
            insurances,
            settings?.UpdatedAtUtc ?? DateTime.UtcNow,
            updatedByName);
    }
}
