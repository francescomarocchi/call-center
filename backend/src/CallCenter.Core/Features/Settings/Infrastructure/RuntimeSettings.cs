using System.Globalization;
using CallCenter.Contracts;

namespace CallCenter.Core.Features.Settings.Infrastructure;

/// <summary>
/// Shared copy of the settings that live routing/tracking needs on every call.
/// The database remains the source of truth; the value is mirrored into the
/// shared state store so every instance sees settings updates immediately.
/// </summary>
public sealed class RuntimeSettings(ISharedStateStore store) : IPbxRuntimeSettings
{
    private const string WrapUpKey = "settings:wrapupSeconds";

    public async Task<int> GetWrapUpSecondsAsync(CancellationToken ct = default)
    {
        var raw = await store.GetAsync(WrapUpKey, ct);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : AppDefaults.WrapUpSeconds;
    }

    public Task SetWrapUpSecondsAsync(int seconds, CancellationToken ct = default) =>
        store.SetAsync(
            WrapUpKey,
            seconds.ToString(CultureInfo.InvariantCulture),
            ttl: null,
            ct);
}
