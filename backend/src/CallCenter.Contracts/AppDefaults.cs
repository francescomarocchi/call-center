namespace CallCenter.Contracts;

/// <summary>Default values used when the user settings row is missing.</summary>
public static class AppDefaults
{
    public const string MySqlServerVersion = "8.4.0";

    public const int CallWindowStartHour = 9;
    public const int CallWindowEndHour = 20;
    public const string CallWindowTimeZone = "Europe/Rome";

    public const int MaxAttempts = 5;
    public const int ClaimLevel = 1;

    public const int CallbackReminderMinutes = 5;
    public const int CallbackWarningMinutes = 60;
    public const int CallbackUrgentMinutes = 10;
    public const int CallbackBannerRefreshSeconds = 60;
    public const int CallbackReminderRefreshSeconds = 60;
    public const int AgendaRefreshSeconds = 30;

    /// <summary>Default after-call work window, in seconds.</summary>
    public const int WrapUpSeconds = 120;

    public const int CallbackListHorizonHours = 24;
    public const int CallbackListLimit = 5;

    public const int ListPageSize = 100;
    public const int ListMaxPageSize = 500;
    public const int CaseSearchMinChars = 2;
    public const int CaseSearchLimit = 20;
    public const int CaseNotesLimit = 500;
    public const int WorkshopMaxDistanceKm = 20;
}

/// <summary>Structural limits that are not user policy.</summary>
public static class AppLimits
{
    public const int HourMinimum = 0;
    public const int HourMaximum = 24;

    public const int MaxAttemptsMinimum = 1;
    public const int MaxAttemptsMaximum = 20;

    public const int ReminderMinutesMinimum = 0;
    public const int ReminderMinutesMaximum = 120;

    public const int ThresholdMinutesMinimum = 0;
    public const int ThresholdMinutesMaximum = 1_440;

    public const int RefreshSecondsMinimum = 5;
    public const int RefreshSecondsMaximum = 3_600;

    public const int WrapUpSecondsMinimum = 0;
    public const int WrapUpSecondsMaximum = 3_600;

    public const int CallbackHorizonHoursMinimum = 1;
    public const int CallbackHorizonHoursMaximum = 168;
    public const int CallbackListLimitMinimum = 1;
    public const int CallbackListLimitMaximum = 50;

    public const int ListPageSizeMinimum = 1;
    public const int ListPageSizeMaximum = 2_000;

    public const int SearchMinCharsMinimum = 1;
    public const int SearchMinCharsMaximum = 10;
    public const int SearchLimitMinimum = 1;
    public const int SearchLimitMaximum = 100;

    public const int NotesLimitMinimum = 1;
    public const int NotesLimitMaximum = 5_000;

    public const int WorkshopMaxDistanceKmMinimum = 1;
    public const int WorkshopMaxDistanceKmMaximum = 500;

    public const int MaxNoteLength = 2_000;
    public const int MaxClaimNumberLength = 64;
    public const int MaxSubstateLength = 64;
    public const int MaxPhoneLength = 32;
    public const int MaxErrorLength = 500;
    public const int MaxErrorPreviewLength = 500;
    public const int MaxSearchInputLength = 40;
    public const int CallbackFutureGraceMinutes = 1;

    public const int PhoneMatchMinimumDigits = 6;
    public const int PhoneMatchSuffixDigits = 10;

    public const int CdrPageSizeMaximum = 2_000;
    public const int MinimumLookbackMinutes = 1;
    public const int TokenExpiryMarginMinutes = 1;
    public const int TokenErrorPreviewLength = 300;
    public const int DefaultTokenLifetimeSeconds = 3_600;
    public const int RealtimeBufferBytes = 16 * 1024;
    public const int DefaultMigrationMaxAttempts = 15;
    public const int DefaultMigrationRetrySeconds = 2;

    public const int CasePriorityHighRank = 3;
    public const int CasePriorityNormalRank = 2;
    public const int CasePriorityLowRank = 1;
}
