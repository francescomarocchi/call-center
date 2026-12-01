using System.Collections.Concurrent;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

/// <summary>
/// Small in-memory availability window for after-call work. It is intentionally
/// separate from <c>call_records</c>: the call is over, but the operator must
/// not receive another backend-routed call while writing the wrap-up.
/// </summary>
public sealed class OperatorWorkState
{
    private readonly ConcurrentDictionary<int, DateTime> _wrapUpUntil = new();

    public void BeginWrapUp(int operatorId, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        _wrapUpUntil[operatorId] = DateTime.UtcNow + duration;
    }

    public void EndWrapUp(int operatorId) => _wrapUpUntil.TryRemove(operatorId, out _);

    public bool IsWrappingUp(int operatorId)
    {
        if (!_wrapUpUntil.TryGetValue(operatorId, out var until))
        {
            return false;
        }

        if (until > DateTime.UtcNow)
        {
            return true;
        }

        _wrapUpUntil.TryRemove(operatorId, out _);
        return false;
    }

    public DateTime? WrapUpUntil(int operatorId)
    {
        if (!_wrapUpUntil.TryGetValue(operatorId, out var until))
        {
            return null;
        }

        if (until > DateTime.UtcNow)
        {
            return until;
        }

        _wrapUpUntil.TryRemove(operatorId, out _);
        return null;
    }
}
