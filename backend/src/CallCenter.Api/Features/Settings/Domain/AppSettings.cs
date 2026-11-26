namespace CallCenter.Api.Features.Settings.Domain;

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
    public int CallWindowStartHour { get; set; } = 9;
    public int CallWindowEndHour { get; set; } = 20;
    public string CallWindowTimeZone { get; set; } = "Europe/Rome";

    /// <summary>Applied to cases created after the change.</summary>
    public int DefaultMaxAttempts { get; set; } = 5;

    /// <summary>How early the callback reminder appears.</summary>
    public int CallbackReminderMinutes { get; set; } = 5;

    public DateTime UpdatedAtUtc { get; set; }
    public int? UpdatedByOperatorId { get; set; }
}
