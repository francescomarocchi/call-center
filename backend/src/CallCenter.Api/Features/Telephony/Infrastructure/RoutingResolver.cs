using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Shared.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

public sealed record RoutingCase(
    int Id,
    int InsuranceId,
    int? AssignedOperatorId,
    string Phone,
    string? ExternalRef,
    string FirstName,
    string LastName,
    string? TaxCode,
    DateTime CreatedAtUtc);

public sealed record RoutingOperator(
    int Id,
    string DisplayName,
    string? Extension,
    int InsuranceId,
    bool IsOnline,
    bool IsBusy,
    DateTime? LastCallAtUtc);

public sealed record RoutingResolution(
    RoutingCase? Case,
    RoutingOperator? Operator,
    string Reason,
    RoutingOperator? PreferredOwner = null);

/// <summary>
/// Routing policy: caller phone -> every open matching case -> the first case
/// that has an available operator. Availability requires an active operator
/// with a current extension, an open browser session and no active call.
/// Owners win over the insurance pool; among equals, the operator with the
/// oldest last call is selected.
///
/// By default unassigned cases are skipped, preserving the "take ownership from
/// the case list" rule. Callers that route an inbound call can pass
/// <c>allowUnassignedCases: true</c>: a single new case is then offered to the
/// insurance pool and assigned to the operator who receives the call.
/// </summary>
public sealed class RoutingResolver(
    IServiceScopeFactory scopes,
    RealtimeConnections realtime,
    OperatorWorkState workState)
{
    private static readonly List<CallLifecycle> BusyStatuses =
    [
        CallLifecycle.Dialing,
        CallLifecycle.Ringing,
        CallLifecycle.Active,
        CallLifecycle.Held
    ];

    public async Task<RoutingResolution> ResolveAsync(
        string phone,
        CancellationToken ct,
        IReadOnlyCollection<string>? allowedExtensions = null,
        bool allowUnassignedCases = false)
    {
        var digits = Digits(phone);
        if (digits.Length < AppLimits.PhoneMatchMinimumDigits)
        {
            return new RoutingResolution(null, null, "NO_CALLER_ID");
        }

        var suffix = digits.Length > AppLimits.PhoneMatchSuffixDigits
            ? digits[^AppLimits.PhoneMatchSuffixDigits..]
            : digits;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();

        var candidates = await db.Cases
            .AsNoTracking()
            .Where(c => c.Status != CaseStatus.Closed && EF.Functions.Like(c.Phone, $"%{suffix}"))
            .OrderByDescending(c => c.CreatedAtUtc)
            .Select(c => new RoutingCase(
                c.Id,
                c.InsuranceId,
                c.AssignedOperatorId,
                c.Phone,
                c.ExternalRef,
                c.FirstName,
                c.LastName,
                c.TaxCode,
                c.CreatedAtUtc))
            .ToListAsync(ct);

        var matchingCases = candidates
            .Where(c => Digits(c.Phone).EndsWith(suffix, StringComparison.Ordinal))
            .ToList();

        if (matchingCases.Count == 0)
        {
            return new RoutingResolution(null, null, "NO_CASE");
        }

        var insuranceIds = matchingCases
            .Select(c => c.InsuranceId)
            .Distinct()
            .ToList();

        var operatorRows = await db.Operators
            .AsNoTracking()
            .Where(o => o.IsActive
                && !o.IsPaused
                && insuranceIds.Contains(o.InsuranceId)
                && o.Extensions.Any(e => e.ValidToUtc == null))
            .Select(o => new RoutingOperator(
                o.Id,
                o.DisplayName,
                o.Extensions
                    .Where(e => e.ValidToUtc == null)
                    .OrderByDescending(e => e.ValidFromUtc)
                    .Select(e => e.Extension)
                    .FirstOrDefault(),
                o.InsuranceId,
                false,
                false,
                null))
            .ToListAsync(ct);

        var operatorIds = operatorRows.Select(o => o.Id).ToList();
        var busyOperatorIds = operatorIds.Count == 0
            ? new List<int>()
            : await db.CallRecords
                .AsNoTracking()
                .Where(r => r.OperatorId != null
                    && operatorIds.Contains(r.OperatorId.Value)
                    && r.EndedAtUtc == null
                    && BusyStatuses.Contains(r.Status))
                .Select(r => r.OperatorId!.Value)
                .Distinct()
                .ToListAsync(ct);

        var lastCalls = operatorIds.Count == 0
            ? new Dictionary<int, DateTime>()
            : await db.CallRecords
                .AsNoTracking()
                .Where(r => r.OperatorId != null && operatorIds.Contains(r.OperatorId.Value))
                .GroupBy(r => r.OperatorId!.Value)
                .Select(g => new { OperatorId = g.Key, LastAt = g.Max(x => x.StartedAtUtc) })
                .ToDictionaryAsync(x => x.OperatorId, x => x.LastAt, ct);

        var busySet = busyOperatorIds.ToHashSet();
        var availableOperators = operatorRows
            .Select(o => o with
            {
                IsOnline = realtime.HasOperator(o.Id),
                IsBusy = busySet.Contains(o.Id) || workState.IsWrappingUp(o.Id),
                LastCallAtUtc = lastCalls.TryGetValue(o.Id, out var lastCall) ? lastCall : null
            })
            .ToList();

        var allowed = allowedExtensions is { Count: > 0 }
            ? allowedExtensions.Select(x => x.Trim()).ToHashSet(StringComparer.Ordinal)
            : null;

        var best = SelectBest(matchingCases, availableOperators, allowed, allowUnassignedCases);
        if (best is not null)
        {
            return best;
        }

        var fallbackCase = matchingCases[0];
        return new RoutingResolution(
            fallbackCase,
            null,
            "NO_OPERATOR",
            FindOwner(fallbackCase, availableOperators));
    }

    internal static RoutingResolution? SelectBest(
        IReadOnlyList<RoutingCase> cases,
        IReadOnlyList<RoutingOperator> operators,
        IReadOnlySet<string>? allowedExtensions = null,
        bool allowUnassignedCases = false)
    {
        var candidates = new List<RoutingCandidate>();

        foreach (var caseRow in cases)
        {
            // By default an unassigned case is not offered to the pool. When
            // the caller explicitly allows it (inbound routing), a new case can
            // be taken by the operator who receives the call.
            if (caseRow.AssignedOperatorId is null && !allowUnassignedCases)
            {
                continue;
            }

            var eligible = operators
                .Where(o => o.InsuranceId == caseRow.InsuranceId
                    && o.IsOnline
                    && !o.IsBusy
                    && !string.IsNullOrWhiteSpace(o.Extension)
                    && (allowedExtensions is null || allowedExtensions.Contains(o.Extension!)))
                .ToList();

            var owner = caseRow.AssignedOperatorId is int ownerId
                ? eligible.FirstOrDefault(o => o.Id == ownerId)
                : null;

            if (owner is not null)
            {
                candidates.Add(new RoutingCandidate(caseRow, owner, IsOwner: true, "CASE_OWNER"));
                continue;
            }

            candidates.AddRange(eligible.Select(o =>
                new RoutingCandidate(caseRow, o, IsOwner: false, "INSURANCE_POOL")));
        }

        var best = candidates
            .OrderBy(c => c.IsOwner ? 0 : 1)
            .ThenBy(c => c.Operator.LastCallAtUtc ?? DateTime.MinValue)
            .ThenByDescending(c => c.Case.CreatedAtUtc)
            .ThenBy(c => c.Operator.Id)
            .FirstOrDefault();

        if (best is null)
        {
            return null;
        }

        return new RoutingResolution(
            best.Case,
            best.Operator,
            best.Reason,
            FindOwner(best.Case, operators));
    }

    private static RoutingOperator? FindOwner(
        RoutingCase caseRow,
        IReadOnlyList<RoutingOperator> operators) =>
        caseRow.AssignedOperatorId is int ownerId
            ? operators.FirstOrDefault(o => o.Id == ownerId && o.InsuranceId == caseRow.InsuranceId)
            : null;

    public static string Digits(string value) => new(value.Where(char.IsDigit).ToArray());

    private sealed record RoutingCandidate(
        RoutingCase Case,
        RoutingOperator Operator,
        bool IsOwner,
        string Reason);
}
