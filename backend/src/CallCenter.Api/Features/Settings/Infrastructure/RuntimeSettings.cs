using CallCenter.Api.Features.Shared.Domain;

namespace CallCenter.Api.Features.Settings.Infrastructure;

/// <summary>
/// In-memory copy of the settings that live routing/tracking needs on every
/// call. The database remains the source of truth; this cache is refreshed at
/// startup and by PUT /api/settings.
/// </summary>
public sealed class RuntimeSettings
{
    private int _wrapUpSeconds = AppDefaults.WrapUpSeconds;

    public int WrapUpSeconds
    {
        get => Volatile.Read(ref _wrapUpSeconds);
        set => Volatile.Write(ref _wrapUpSeconds, value);
    }
}
