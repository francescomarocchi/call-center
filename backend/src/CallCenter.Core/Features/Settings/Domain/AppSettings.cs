using CallCenter.Core.Features.Shared.Domain;

namespace CallCenter.Core.Features.Settings.Domain;

/// <summary>
/// Singleton row with the settings that can be changed at runtime.
/// Deployment secrets (PBX host, client id/secret, DID) stay in environment
/// configuration and are intentionally not stored here.
/// </summary>
public sealed class AppSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    public bool CallWindowEnabled { get; set; } = true;
    public int CallWindowStartHour { get; set; } = AppDefaults.CallWindowStartHour;
    public int CallWindowEndHour { get; set; } = AppDefaults.CallWindowEndHour;
    public string CallWindowTimeZone { get; set; } = AppDefaults.CallWindowTimeZone;

    /// <summary>Applied to cases created after the change.</summary>
    /// <summary>
    /// Global attempt cap applied to every case, existing ones included. Cases
    /// store only their AttemptCount.
    /// </summary>
    public int DefaultMaxAttempts { get; set; } = AppDefaults.MaxAttempts;

    /// <summary>
    /// Seconds the operator is kept out of backend routing after a call ends,
    /// so the wrap-up can be completed. The 3CX queue has its own Wrap-Up Time.
    /// </summary>
    public int WrapUpSeconds { get; set; } = AppDefaults.WrapUpSeconds;

    /// <summary>How early the callback reminder appears.</summary>
    public int CallbackReminderMinutes { get; set; } = AppDefaults.CallbackReminderMinutes;

    /// <summary>Minutes before due when a callback turns orange.</summary>
    public int CallbackWarningMinutes { get; set; } = AppDefaults.CallbackWarningMinutes;

    /// <summary>Minutes before due when a callback turns red.</summary>
    public int CallbackUrgentMinutes { get; set; } = AppDefaults.CallbackUrgentMinutes;

    /// <summary>How often the queue callback banners reload.</summary>
    public int CallbackBannerRefreshSeconds { get; set; } = AppDefaults.CallbackBannerRefreshSeconds;

    /// <summary>How often the global reminder toast reloads.</summary>
    public int CallbackReminderRefreshSeconds { get; set; } = AppDefaults.CallbackReminderRefreshSeconds;

    /// <summary>How often the agenda drawer reloads.</summary>
    public int AgendaRefreshSeconds { get; set; } = AppDefaults.AgendaRefreshSeconds;

    /// <summary>How far ahead the queue callback banners look.</summary>
    public int CallbackListHorizonHours { get; set; } = AppDefaults.CallbackListHorizonHours;

    /// <summary>Maximum number of cases returned by the callback banners.</summary>
    public int CallbackListLimit { get; set; } = AppDefaults.CallbackListLimit;

    /// <summary>Default page size for list endpoints.</summary>
    public int ListPageSize { get; set; } = AppDefaults.ListPageSize;

    /// <summary>Maximum page size accepted by list endpoints.</summary>
    public int ListMaxPageSize { get; set; } = AppDefaults.ListMaxPageSize;

    /// <summary>Minimum characters before the case lookup starts.</summary>
    public int CaseSearchMinChars { get; set; } = AppDefaults.CaseSearchMinChars;

    /// <summary>Maximum number of cases returned by lookup.</summary>
    public int CaseSearchLimit { get; set; } = AppDefaults.CaseSearchLimit;

    /// <summary>Maximum number of notes shown for a case.</summary>
    public int CaseNotesLimit { get; set; } = AppDefaults.CaseNotesLimit;

    /// <summary>Maximum driving distance (km) allowed between customer and carbodyshop.</summary>
    public int WorkshopMaxDistanceKm { get; set; } = AppDefaults.WorkshopMaxDistanceKm;

    public DateTime UpdatedAtUtc { get; set; }
    public int? UpdatedByOperatorId { get; set; }
}
