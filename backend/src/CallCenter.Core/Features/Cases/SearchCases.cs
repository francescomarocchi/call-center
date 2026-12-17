using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

/// <summary>
/// Screen 16a/16b: identify an unknown caller by plate then surname. Searches
/// every case of the operator's company, including closed ones, because the
/// caller may be calling about an old case.
/// </summary>
public static class SearchCases
{
    public static async Task<IResult> Handle(
        string? q,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var minChars = Math.Clamp(
            settings?.CaseSearchMinChars ?? AppDefaults.CaseSearchMinChars,
            AppLimits.SearchMinCharsMinimum,
            AppLimits.SearchMinCharsMaximum);
        var limit = Math.Clamp(
            settings?.CaseSearchLimit ?? AppDefaults.CaseSearchLimit,
            AppLimits.SearchLimitMinimum,
            AppLimits.SearchLimitMaximum);

        var term = q?.Trim();
        if (string.IsNullOrWhiteSpace(term) || term.Length < minChars)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["q"] =
                [
                    $"Type at least {minChars} characters (plate, surname, phone or claim number)."
                ]
            });
        }

        var items = await db.Cases
            .AsNoTracking()
            .Where(x =>
                x.InsuranceId == op.InsuranceId &&
                (x.FirstName.Contains(term) ||
                 x.LastName.Contains(term) ||
                 x.Phone.Contains(term) ||
                 (x.Plate != null && x.Plate.Contains(term)) ||
                 (x.ClaimNumber != null && x.ClaimNumber.Contains(term)) ||
                 (x.ExternalRef != null && x.ExternalRef.Contains(term))))
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Take(limit)
            .Select(CaseProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
