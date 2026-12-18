using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public sealed record CreateCaseNoteRequest(string? Body, string? Visibility);

public static class CreateCaseNote
{
    public const int MaxBodyLength = CaseNote.MaxBodyLength;

    public static async Task<IResult> Handle(
        int id,
        CreateCaseNoteRequest request,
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

        var caseFile = await db.Cases
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);

        if (caseFile is null)
        {
            return Results.NotFound();
        }

        if (caseFile.Status == CaseStatus.Closed || caseFile.Outcome is not null)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "A closed case cannot be modified.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var body = request.Body?.Trim();
        var errors = new Dictionary<string, string[]>();

        var visibility = CaseNoteVisibility.Internal;
        if (!string.IsNullOrWhiteSpace(request.Visibility))
        {
            if (!Enum.TryParse<CaseNoteVisibility>(request.Visibility, true, out visibility) ||
                !Enum.IsDefined(visibility))
            {
                errors["visibility"] = ["Visibility must be Internal or External."];
            }
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            errors["body"] = ["Note text is required."];
        }
        else if (body.Length > MaxBodyLength)
        {
            errors["body"] = [$"Note text cannot exceed {MaxBodyLength} characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var note = new CaseNote
        {
            CaseId = id,
            AuthorOperatorId = op.Id,
            Body = body!,
            Visibility = visibility,
            // Stored as UTC; the frontend converts it to the local time zone.
            CreatedAtUtc = DateTime.UtcNow
        };

        db.CaseNotes.Add(note);
        await db.SaveChangesAsync(ct);

        var dto = new CaseNoteDto(
            note.Id,
            note.CaseId,
            note.Body,
            note.Visibility.ToString(),
            note.AuthorOperatorId,
            op.DisplayName,
            DateTime.SpecifyKind(note.CreatedAtUtc, DateTimeKind.Utc));

        return Results.Created($"/api/cases/{id}/notes/{note.Id}", dto);
    }
}
