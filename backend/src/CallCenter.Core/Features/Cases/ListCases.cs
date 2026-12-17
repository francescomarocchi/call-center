using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public static class ListCases
{
    public static async Task<IResult> Handle(
        CallCenterDbContext db,
        ICurrentUser user,
        bool? assignedToMe,
        CaseStatus? status,
        string? search,
        string? queue,
        int? take,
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

        var query = db.Cases
            .AsNoTracking()
            .Where(x => x.InsuranceId == op.InsuranceId);

        var now = DateTime.UtcNow;
        var normalizedQueue = queue?.Trim().ToLowerInvariant() ?? "all";
        var orderedByPriority = normalizedQueue is not ("closed" or "mine" or "todo");
        switch (normalizedQueue)
        {
            // Wireframe filters (A1 "Code di lavoro").
            case "all":
            case "":
                query = query.Where(x =>
                    x.Status != CaseStatus.Closed && x.Outcome == null);
                break;
            case "claim-not-open":
                query = query.Where(x =>
                    x.ClaimStatus == ClaimStatus.NotOpen &&
                    x.Status != CaseStatus.Closed &&
                    x.Outcome == null);
                break;
            case "claim-open":
                query = query.Where(x =>
                    x.ClaimStatus == ClaimStatus.Open &&
                    x.Status != CaseStatus.Closed &&
                    x.Outcome == null);
                break;
            case "callback":
                query = query.Where(x =>
                    x.State == CaseState.ToCallBack &&
                    x.Status != CaseStatus.Closed &&
                    x.Outcome == null);
                break;
            case "waiting-claim":
                query = query.Where(x =>
                    x.Outcome == CaseOutcome.Channeled &&
                    x.ClaimStatus == ClaimStatus.NotOpen);
                break;

            // Kept for the earlier queue tabs and bookmarked links.
            case "todo":
                query = query.Where(x =>
                    x.Status == CaseStatus.New || x.Status == CaseStatus.Assigned);
                break;
            case "progress":
                query = query.Where(x => x.Status == CaseStatus.InProgress);
                break;
            case "mine":
                query = query.Where(x =>
                    x.AssignedOperatorId == op.Id && x.Status != CaseStatus.Closed);
                break;
            case "closed":
                // Channeled cases keep Status=InProgress while waiting for the
                // claim, but they already have a definitive outcome and belong
                // in the completed-cases archive.
                query = query.Where(x =>
                    x.Status == CaseStatus.Closed || x.Outcome != null);
                break;
            default:
                return Results.BadRequest(new
                {
                    error = "Unknown queue",
                    allowed = new[]
                    {
                        "all", "claim-not-open", "claim-open", "callback", "waiting-claim",
                        "todo", "progress", "mine", "closed"
                    }
                });
        }

        if (assignedToMe == true)
        {
            query = query.Where(x => x.AssignedOperatorId == op.Id);
        }

        if (status is not null)
        {
            query = query.Where(x => x.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x =>
                x.FirstName.Contains(term) ||
                x.LastName.Contains(term) ||
                x.Phone.Contains(term) ||
                (x.ExternalRef != null && x.ExternalRef.Contains(term)) ||
                (x.ClaimNumber != null && x.ClaimNumber.Contains(term)) ||
                (x.Plate != null && x.Plate.Contains(term)) ||
                x.Insurance.Code.Contains(term));
        }

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var defaultPageSize = Math.Clamp(
            settings?.ListPageSize ?? AppDefaults.ListPageSize,
            AppLimits.ListPageSizeMinimum,
            AppLimits.ListPageSizeMaximum);
        var maxPageSize = Math.Clamp(
            settings?.ListMaxPageSize ?? AppDefaults.ListMaxPageSize,
            AppLimits.ListPageSizeMinimum,
            AppLimits.ListPageSizeMaximum);
        var limit = Math.Clamp(
            take ?? defaultPageSize,
            AppLimits.ListPageSizeMinimum,
            maxPageSize);

        // "A callback at the agreed time jumps to the top of the queue",
        // then priority, then due date, then oldest first.
        var ordered = normalizedQueue == "closed"
            ? query.OrderByDescending(x => x.UpdatedAtUtc)
            : orderedByPriority
                ? query
                    .OrderByDescending(x =>
                        x.Callbacks.Any(cb =>
                            cb.SupersededAtUtc == null &&
                            cb.DeletedAtUtc == null &&
                            cb.CallbackAtUtc <= now))
                    .ThenByDescending(x =>
                        x.Priority == CasePriority.High ? AppLimits.CasePriorityHighRank :
                        x.Priority == CasePriority.Normal ? AppLimits.CasePriorityNormalRank :
                        AppLimits.CasePriorityLowRank)
                    .ThenBy(x => x.DueAtUtc == null)
                    .ThenBy(x => x.DueAtUtc)
                    .ThenBy(x => x.CreatedAtUtc)
                : query
                    .OrderByDescending(x =>
                        x.Callbacks.Any(cb =>
                            cb.SupersededAtUtc == null &&
                            cb.DeletedAtUtc == null &&
                            cb.CallbackAtUtc <= now))
                    .ThenByDescending(x =>
                        x.Priority == CasePriority.High ? AppLimits.CasePriorityHighRank :
                        x.Priority == CasePriority.Normal ? AppLimits.CasePriorityNormalRank :
                        AppLimits.CasePriorityLowRank)
                    .ThenBy(x => x.CreatedAtUtc);

        var items = await ordered
            .Take(limit)
            .Select(CaseProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
