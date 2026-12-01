using System.Collections.Concurrent;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

/// <summary>
/// A call that rang while the case owner was busy and was not routed to them.
/// It is informational only: the call keeps its normal path (another operator
/// or the fallback queue), so this is not part of <c>CallRecord</c>.
/// </summary>
public sealed record CallWaitingView(
    string Id,
    string Phone,
    string? CallerName,
    int? CaseId,
    string? ExternalRef,
    string? FirstName,
    string? LastName,
    string? TaxCode,
    string? CaseStatus,
    string? QueueDn,
    string? HandledByExtension,
    string? HandledByName,
    int OperatorId,
    DateTime AtUtc,
    string? HistoryId);

/// <summary>
/// Keeps the busy-owner notices until the operator dismisses them, so a
/// reconnect or a page reload does not lose the information.
/// </summary>
public sealed class CallWaitingRegistry
{
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(4);
    private static readonly TimeSpan MatchWindow = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, CallWaitingView> _notices = new();

    public void Set(CallWaitingView notice) => _notices[notice.Id] = notice;

    public bool Remove(string id, int operatorId)
    {
        if (!_notices.TryGetValue(id, out var notice) || notice.OperatorId != operatorId)
        {
            return false;
        }

        return _notices.TryRemove(id, out _);
    }

    public IReadOnlyList<CallWaitingView> For(int operatorId)
    {
        Cleanup();
        return _notices.Values
            .Where(x => x.OperatorId == operatorId)
            .OrderBy(x => x.AtUtc)
            .ToArray();
    }

    /// <summary>
    /// Finds the most recent waiting notice for a caller, regardless of which
    /// operator was notified. A queue call can be delivered to another agent,
    /// but the case details still belong to this caller.
    /// </summary>
    public CallWaitingView? FindByPhone(string phone)
    {
        Cleanup();
        var cutoff = DateTime.UtcNow - MatchWindow;
        return _notices.Values
            .Where(x => x.AtUtc >= cutoff && SamePhone(x.Phone, phone))
            .OrderByDescending(x => x.AtUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// Removes the notice for the operator who actually received the queue
    /// call, so the orange banner is replaced by the blue live-call banner.
    /// </summary>
    public CallWaitingView? RemoveByPhone(int operatorId, string phone)
    {
        Cleanup();
        var cutoff = DateTime.UtcNow - MatchWindow;
        var match = _notices.Values
            .Where(x => x.OperatorId == operatorId
                && x.AtUtc >= cutoff
                && SamePhone(x.Phone, phone))
            .OrderByDescending(x => x.AtUtc)
            .FirstOrDefault();

        return match is not null && _notices.TryRemove(match.Id, out var removed)
            ? removed
            : null;
    }

    private void Cleanup()
    {
        var cutoff = DateTime.UtcNow - Ttl;
        foreach (var entry in _notices)
        {
            if (entry.Value.AtUtc < cutoff)
            {
                _notices.TryRemove(entry.Key, out _);
            }
        }
    }

    private static bool SamePhone(string? left, string? right)
    {
        var leftDigits = RoutingResolver.Digits(left ?? string.Empty);
        var rightDigits = RoutingResolver.Digits(right ?? string.Empty);
        if (leftDigits.Length == 0 || rightDigits.Length == 0)
        {
            return false;
        }

        var length = Math.Min(10, Math.Min(leftDigits.Length, rightDigits.Length));
        return leftDigits.EndsWith(rightDigits[^length..], StringComparison.Ordinal);
    }
}
