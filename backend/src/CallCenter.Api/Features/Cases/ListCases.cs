using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Cases;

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

        var normalizedQueue = queue?.Trim().ToLowerInvariant() ?? "all";
        var orderedQueue = normalizedQueue is not ("all" or "");
        switch (normalizedQueue)
        {
            case "all":
            case "":
                break;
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
                query = query.Where(x => x.Status == CaseStatus.Closed);
                break;
            default:
                return Results.BadRequest(new
                {
                    error = "Unknown queue",
                    allowed = new[] { "all", "todo", "progress", "mine", "closed" }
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
                (x.ExternalRef != null && x.ExternalRef.Contains(term)));
        }

        var limit = Math.Clamp(take ?? 100, 1, 500);
        var ordered = orderedQueue
            ? query
                .OrderByDescending(x => x.Priority)
                .ThenBy(x => x.CreatedAtUtc)
            : query.OrderByDescending(x => x.CreatedAtUtc);
        var items = await ordered
            .Take(limit)
            .Select(CaseProjection.Value)
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
