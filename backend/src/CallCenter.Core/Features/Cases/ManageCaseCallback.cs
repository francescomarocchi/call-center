using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public sealed record UpdateCaseCallbackRequest(
    string? Kind,
    DateTime? CallbackAtUtc,
    string? Note);

/// <summary>
/// Operator edits from the agenda drawer. Editing appends a new history entry
/// and supersedes the old one; deleting only marks the row as deleted.
/// </summary>
public static class ManageCaseCallback
{
    public static async Task<IResult> Update(
        int id,
        long callbackId,
        UpdateCaseCallbackRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return NotActivated();
        }

        var callback = await FindActiveAsync(db, id, callbackId, op.InsuranceId, ct);
        if (callback is null)
        {
            return Results.NotFound();
        }

        if (callback.Case.Status == CaseStatus.Closed || callback.Case.Outcome is not null)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "A closed case cannot be modified.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var errors = new Dictionary<string, string[]>();

        if (!TryParseKind(request.Kind, out var kind))
        {
            errors["kind"] = ["Kind must be Agreed or Mine."];
        }

        var callbackAt = Normalize(request.CallbackAtUtc);
        if (callbackAt is null)
        {
            errors["callbackAtUtc"] = ["A callback date and time is required."];
        }

        var note = request.Note?.Trim();
        if (note is { Length: > AppLimits.MaxNoteLength })
        {
            errors["note"] = [$"Note cannot exceed {AppLimits.MaxNoteLength} characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var now = DateTime.UtcNow;
        callback.SupersededAtUtc = now;
        db.CaseCallbacks.Add(new CaseCallback
        {
            CaseId = id,
            CallId = callback.CallId,
            CreatedByOperatorId = op.Id,
            Kind = kind,
            CallbackAtUtc = callbackAt!.Value,
            Note = note,
            CreatedAtUtc = now,
        });

        await db.SaveChangesAsync(ct);

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

        return Results.Ok(dto);
    }

    public static async Task<IResult> Delete(
        int id,
        long callbackId,
        CallCenterDbContext db,
        ICurrentUser user,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return NotActivated();
        }

        var callback = await FindActiveAsync(db, id, callbackId, op.InsuranceId, ct);
        if (callback is null)
        {
            return Results.NotFound();
        }

        if (callback.Case.Status == CaseStatus.Closed || callback.Case.Outcome is not null)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "A closed case cannot be modified.",
                statusCode: StatusCodes.Status409Conflict);
        }

        callback.DeletedAtUtc = DateTime.UtcNow;
        callback.DeletedByOperatorId = op.Id;
        await db.SaveChangesAsync(ct);

        return Results.NoContent();
    }

    private static Task<CaseCallback?> FindActiveAsync(
        CallCenterDbContext db,
        int caseId,
        long callbackId,
        int insuranceId,
        CancellationToken ct) =>
        db.CaseCallbacks
            .Include(x => x.Case)
            .FirstOrDefaultAsync(x =>
                x.Id == callbackId &&
                x.CaseId == caseId &&
                x.Case.InsuranceId == insuranceId &&
                x.SupersededAtUtc == null &&
                x.DeletedAtUtc == null, ct);

    private static IResult NotActivated() =>
        Results.Problem(
            title: "Operator not activated",
            detail: "Call POST /api/me/activate first.",
            statusCode: StatusCodes.Status403Forbidden);

    private static DateTime? Normalize(DateTime? value)
    {
        if (value is null)
        {
            return null;
        }

        return value.Value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
            : value.Value.ToUniversalTime();
    }

    private static bool TryParseKind(string? raw, out CallbackKind kind)
    {
        kind = default;
        return !string.IsNullOrWhiteSpace(raw) &&
               Enum.TryParse(raw, true, out kind) &&
               Enum.IsDefined(kind);
    }
}
