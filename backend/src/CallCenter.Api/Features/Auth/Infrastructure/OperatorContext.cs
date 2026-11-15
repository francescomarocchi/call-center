using CallCenter.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Infrastructure.Persistence;

public static class OperatorContext
{
    public static Task<Operator?> FindAsync(CallCenterDbContext db, string cognitoSub, CancellationToken ct) =>
        db.Operators
            .Include(x => x.Insurance)
            .SingleOrDefaultAsync(x => x.CognitoSub == cognitoSub, ct);
}
