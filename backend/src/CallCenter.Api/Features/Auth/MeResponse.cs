using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Insurances.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Auth;

public sealed record InsuranceRef(int Id, string Code, string Name, string? ContactPhone);

public sealed record MeResponse(
    int Id,
    string DisplayName,
    string? Email,
    string? Extension,
    InsuranceRef Insurance,
    bool IsActive)
{
    public static async Task<MeResponse> CreateAsync(
        CallCenterDbContext db,
        Operator op,
        CancellationToken ct)
    {
        var extension = await db.OperatorExtensions
            .Where(x => x.OperatorId == op.Id && x.ValidToUtc == null)
            .OrderByDescending(x => x.ValidFromUtc)
            .Select(x => x.Extension)
            .FirstOrDefaultAsync(ct);

        return new MeResponse(
            op.Id,
            op.DisplayName,
            op.Email,
            extension,
            new InsuranceRef(op.Insurance.Id, op.Insurance.Code, op.Insurance.Name, op.Insurance.ContactPhone),
            op.IsActive);
    }
}
