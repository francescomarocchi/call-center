using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Settings.Domain;
using CallCenter.Core.Features.Shared.Domain;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Auth;

public sealed record InsuranceRef(int Id, string Code, string Name, string? ContactPhone);

public sealed record CallWindowRef(bool Enabled, int StartHour, int EndHour, string TimeZone);

public sealed record MeResponse(
    int Id,
    string DisplayName,
    string? Email,
    string? Extension,
    InsuranceRef Insurance,
    CallWindowRef CallWindow,
    int CallbackReminderMinutes,
    int CallbackWarningMinutes,
    int CallbackUrgentMinutes,
    int CallbackBannerRefreshSeconds,
    int CallbackReminderRefreshSeconds,
    int AgendaRefreshSeconds,
    int CaseSearchMinChars,
    int DefaultMaxAttempts,
    bool IsPaused,
    DateTime? PausedAtUtc,
    bool IsActive)
{
    public static async Task<MeResponse> CreateAsync(
        CallCenterDbContext db,
        Operator op,
        CancellationToken ct)
    {
        var extension = await db.OperatorExtensions
            .Where(x => x.OperatorId == op.Id && x.ValidToUtc == null)
            .OrderByDescending(x => x.ValidFromUtc)
            .Select(x => x.Extension)
            .FirstOrDefaultAsync(ct);

        var settings = await db.AppSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(ct);

        return new MeResponse(
            op.Id,
            op.DisplayName,
            op.Email,
            extension,
            new InsuranceRef(op.Insurance.Id, op.Insurance.Code, op.Insurance.Name, op.Insurance.ContactPhone),
            new CallWindowRef(
                settings?.CallWindowEnabled ?? true,
                settings?.CallWindowStartHour ?? AppDefaults.CallWindowStartHour,
                settings?.CallWindowEndHour ?? AppDefaults.CallWindowEndHour,
                settings?.CallWindowTimeZone ?? AppDefaults.CallWindowTimeZone),
            settings?.CallbackReminderMinutes ?? AppDefaults.CallbackReminderMinutes,
            settings?.CallbackWarningMinutes ?? AppDefaults.CallbackWarningMinutes,
            settings?.CallbackUrgentMinutes ?? AppDefaults.CallbackUrgentMinutes,
            settings?.CallbackBannerRefreshSeconds ?? AppDefaults.CallbackBannerRefreshSeconds,
            settings?.CallbackReminderRefreshSeconds ?? AppDefaults.CallbackReminderRefreshSeconds,
            settings?.AgendaRefreshSeconds ?? AppDefaults.AgendaRefreshSeconds,
            settings?.CaseSearchMinChars ?? AppDefaults.CaseSearchMinChars,
            settings?.DefaultMaxAttempts ?? AppDefaults.MaxAttempts,
            op.IsPaused,
            op.PausedAtUtc,
            op.IsActive);
    }
}
