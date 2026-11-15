using CallCenter.Api.Domain;
using CallCenter.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Infrastructure.Telephony;

public sealed record RoutingCase(
    int Id,
    int InsuranceId,
    int? AssignedOperatorId,
    string Phone,
    string? ExternalRef,
    string FirstName,
    string LastName,
    string? TaxCode);

public sealed record RoutingOperator(int Id, string DisplayName, string? Extension);

public sealed record RoutingResolution(
    RoutingCase? Case,
    RoutingOperator? Operator,
    string Reason);

/// <summary>
/// Pure(ish) routing policy: caller phone -> open case -> owner, else the
/// first active operator of the case insurance with a current extension.
/// </summary>
public sealed class RoutingResolver(IServiceScopeFactory scopes)
{
    public async Task<RoutingResolution> ResolveAsync(string phone, CancellationToken ct)
    {
        var digits = Digits(phone);
        if (digits.Length < 6)
        {
            return new RoutingResolution(null, null, "NO_CALLER_ID");
        }

        var suffix = digits.Length > 10 ? digits[^10..] : digits;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();

        var candidates = await db.Cases
            .AsNoTracking()
            .Where(c => c.Status != CaseStatus.Closed && EF.Functions.Like(c.Phone, $"%{suffix}"))
            .OrderByDescending(c => c.CreatedAtUtc)
            .Take(5)
            .Select(c => new RoutingCase(
                c.Id,
                c.InsuranceId,
                c.AssignedOperatorId,
                c.Phone,
                c.ExternalRef,
                c.FirstName,
                c.LastName,
                c.TaxCode))
            .ToListAsync(ct);

        var caseRow = candidates.FirstOrDefault(c =>
            Digits(c.Phone).EndsWith(suffix, StringComparison.Ordinal));

        if (caseRow is null)
        {
            return new RoutingResolution(null, null, "NO_CASE");
        }

        if (caseRow.AssignedOperatorId is int ownerId)
        {
            var owner = await LoadOperatorAsync(db, ownerId, caseRow.InsuranceId, ct);
            if (owner is not null && !string.IsNullOrWhiteSpace(owner.Extension))
            {
                return new RoutingResolution(caseRow, owner, "CASE_OWNER");
            }
        }

        var pooled = await db.Operators
            .AsNoTracking()
            .Where(o => o.IsActive
                && o.InsuranceId == caseRow.InsuranceId
                && o.Extensions.Any(e => e.ValidToUtc == null))
            .OrderBy(o => o.Id)
            .Select(o => new RoutingOperator(
                o.Id,
                o.DisplayName,
                o.Extensions
                    .Where(e => e.ValidToUtc == null)
                    .OrderByDescending(e => e.ValidFromUtc)
                    .Select(e => e.Extension)
                    .FirstOrDefault()))
            .FirstOrDefaultAsync(ct);

        return pooled is not null && !string.IsNullOrWhiteSpace(pooled.Extension)
            ? new RoutingResolution(caseRow, pooled, "INSURANCE_POOL")
            : new RoutingResolution(caseRow, null, "NO_OPERATOR");
    }

    private static Task<RoutingOperator?> LoadOperatorAsync(
        CallCenterDbContext db,
        int operatorId,
        int insuranceId,
        CancellationToken ct) =>
        db.Operators
            .AsNoTracking()
            .Where(o => o.Id == operatorId && o.IsActive && o.InsuranceId == insuranceId)
            .Select(o => new RoutingOperator(
                o.Id,
                o.DisplayName,
                o.Extensions
                    .Where(e => e.ValidToUtc == null)
                    .OrderByDescending(e => e.ValidFromUtc)
                    .Select(e => e.Extension)
                    .FirstOrDefault()))
            .FirstOrDefaultAsync(ct);

    public static string Digits(string value) => new(value.Where(char.IsDigit).ToArray());
}
