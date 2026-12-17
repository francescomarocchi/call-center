using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Auth;

public sealed record SetExtensionRequest(string? Extension);

public static class SetMyExtension
{
    public static async Task<IResult> Handle(
        SetExtensionRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        IQueueStatusService queueStatus,
        CancellationToken ct)
    {
        if (!ExtensionNumber.IsValid(request.Extension))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["extension"] = ["Extension must be 2-6 digits."]
            });
        }

        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return Results.Problem(
                title: "Operator not activated",
                detail: "Call POST /api/me/activate first.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var now = DateTime.UtcNow;
        await ActivateMe.CloseCurrentExtensionsAsync(db, op.Id, now, ct);
        db.OperatorExtensions.Add(new OperatorExtension
        {
            OperatorId = op.Id,
            Extension = request.Extension!.Trim(),
            ValidFromUtc = now
        });

        await db.SaveChangesAsync(ct);

        if (op.IsPaused)
        {
            await queueStatus.SetQueueStatusAsync(
                request.Extension!.Trim(),
                loggedIn: false,
                CancellationToken.None);
        }

        return Results.Ok(await MeResponse.CreateAsync(db, op, ct));
    }
}
