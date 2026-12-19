using CallCenter.Contracts.Pbx;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>
/// Core-side cache of the PBX connection status. The edge owns the real 3CX
/// connection and publishes <c>telephony.status</c> events; the core never
/// reaches into the edge gateway directly.
/// </summary>
public sealed class CoreTelephonyStatusStore : ITelephonyStatusSource
{
    private readonly object _gate = new();
    private TelephonyStatusSnapshot _status;

    public CoreTelephonyStatusStore(IOptions<TelephonyOptions> options)
    {
        var value = options.Value;
        _status = new TelephonyStatusSnapshot(
            value.IsConfigured,
            false,
            value.ResolvedAppDn,
            value.Extension,
            null,
            DateTime.UtcNow);
    }

    public TelephonyStatusSnapshot Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    public void Update(PbxTelephonyStatusPayload update)
    {
        lock (_gate)
        {
            _status = new TelephonyStatusSnapshot(
                update.Enabled,
                update.Connected,
                update.AppDn,
                update.Extension,
                update.LastError,
                update.UpdatedAtUtc);
        }
    }
}
