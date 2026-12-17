using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Insurances;

public static class ListInsurances
{
    public sealed record Response(int Id, string Code, string Name, string? ContactPhone);

    public static async Task<IResult> Handle(CallCenterDbContext db, CancellationToken ct)
    {
        var items = await db.Insurances
            .AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .Select(x => new Response(x.Id, x.Code, x.Name, x.ContactPhone))
            .ToListAsync(ct);

        return Results.Ok(items);
    }
}
