using System.Text.Json;
using CallCenter.Contracts;
using CallCenter.Contracts.Serialization;

namespace CallCenter.PbxEdge;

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
/// reconnect or a page reload does not lose the information. Backed by the
/// shared state store with a TTL.
/// </summary>
public sealed class CallWaitingRegistry(ISharedStateStore store)
{
    private const string Prefix = "callwaiting:";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(4);
    private static readonly TimeSpan MatchWindow = TimeSpan.FromMinutes(15);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }

    public Task SetAsync(CallWaitingView notice, CancellationToken ct = default) =>
        store.SetAsync(
            $"{Prefix}{notice.Id}",
            JsonSerializer.Serialize(notice, JsonOptions),
            Ttl,
            ct);

    public async Task<bool> RemoveAsync(string id, int operatorId, CancellationToken ct = default)
    {
        var raw = await store.GetAsync($"{Prefix}{id}", ct);
        var notice = raw is null ? null : Deserialize(raw);
        if (notice is null || notice.OperatorId != operatorId)
        {
            return false;
        }

        return await store.TryRemoveAsync($"{Prefix}{id}", ct);
    }

    public async Task<IReadOnlyList<CallWaitingView>> ForAsync(
        int operatorId,
        CancellationToken ct = default)
    {
        var notices = await LoadAllAsync(ct);
        return notices
            .Where(x => x.OperatorId == operatorId)
            .OrderBy(x => x.AtUtc)
            .ToList();
    }

    /// <summary>
    /// Finds the most recent waiting notice for a caller, regardless of which
    /// operator was notified. A queue call can be delivered to another agent,
    /// but the case details still belong to this caller.
    /// </summary>
    public async Task<CallWaitingView?> FindByPhoneAsync(
        string phone,
        CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow - MatchWindow;
        var notices = await LoadAllAsync(ct);
        return notices
            .Where(x => x.AtUtc >= cutoff && SamePhone(x.Phone, phone))
            .OrderByDescending(x => x.AtUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// Removes the notice for the operator who actually received the queue
    /// call, so the orange banner is replaced by the blue live-call banner.
    /// </summary>
    public async Task<CallWaitingView?> RemoveByPhoneAsync(
        int operatorId,
        string phone,
        CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow - MatchWindow;
        var notices = await LoadAllAsync(ct);
        var match = notices
            .Where(x => x.OperatorId == operatorId
                && x.AtUtc >= cutoff
                && SamePhone(x.Phone, phone))
            .OrderByDescending(x => x.AtUtc)
            .FirstOrDefault();

        if (match is null)
        {
            return null;
        }

        return await store.TryRemoveAsync($"{Prefix}{match.Id}", ct) ? match : null;
    }

    private async Task<List<CallWaitingView>> LoadAllAsync(CancellationToken ct)
    {
        var result = new List<CallWaitingView>();
        foreach (var entry in await store.ListAsync(Prefix, ct))
        {
            var notice = Deserialize(entry.Value);
            if (notice is not null)
            {
                result.Add(notice);
            }
        }

        return result;
    }

    private static CallWaitingView? Deserialize(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<CallWaitingView>(value, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool SamePhone(string? left, string? right)
    {
        var leftDigits = PhoneNumbers.Digits(left);
        var rightDigits = PhoneNumbers.Digits(right);
        if (leftDigits.Length == 0 || rightDigits.Length == 0)
        {
            return false;
        }

        var length = Math.Min(10, Math.Min(leftDigits.Length, rightDigits.Length));
        return leftDigits.EndsWith(rightDigits[^length..], StringComparison.Ordinal);
    }
}
