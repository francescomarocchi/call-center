using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using Microsoft.EntityFrameworkCore;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;

namespace CallCenter.Core.Features.Auth.Infrastructure;

public static class OperatorContext
{
    public static Task<Operator?> FindAsync(CallCenterDbContext db, string cognitoSub, CancellationToken ct) =>
        db.Operators
            .Include(x => x.Insurance)
            .SingleOrDefaultAsync(x => x.CognitoSub == cognitoSub, ct);
}
