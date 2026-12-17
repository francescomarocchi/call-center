using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public static class ListCaseNotes
{
    public static async Task<IResult> Handle(
        int id,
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

        var caseExists = await db.Cases
            .AnyAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);

        if (!caseExists)
        {
            return Results.NotFound();
        }

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var limit = Math.Clamp(
            settings?.CaseNotesLimit ?? AppDefaults.CaseNotesLimit,
            AppLimits.NotesLimitMinimum,
            AppLimits.NotesLimitMaximum);

        var notes = await db.CaseNotes
            .AsNoTracking()
            .Where(x => x.CaseId == id)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(limit)
            .Select(CaseNoteProjection.Value)
            .ToListAsync(ct);

        // MySQL returns datetime without a Kind. The column is written in UTC,
        // so re-tag it before serialisation: the browser then converts it to
        // the operator's local time zone.
        return Results.Ok(notes
            .Select(note => note with
            {
                CreatedAtUtc = DateTime.SpecifyKind(note.CreatedAtUtc, DateTimeKind.Utc)
            })
            .ToArray());
    }
}
