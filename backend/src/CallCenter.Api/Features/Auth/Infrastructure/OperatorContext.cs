using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Insurances.Domain;
using Microsoft.EntityFrameworkCore;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;

namespace CallCenter.Api.Features.Auth.Infrastructure;

public static class OperatorContext
{
    public static Task<Operator?> FindAsync(CallCenterDbContext db, string cognitoSub, CancellationToken ct) =>
        db.Operators
            .Include(x => x.Insurance)
            .SingleOrDefaultAsync(x => x.CognitoSub == cognitoSub, ct);
}
