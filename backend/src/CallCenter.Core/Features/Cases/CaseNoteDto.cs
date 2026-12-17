using System.Linq.Expressions;

namespace CallCenter.Core.Features.Cases;

public sealed record CaseNoteDto(
    long Id,
    int CaseId,
    string Body,
    string Visibility,
    int AuthorOperatorId,
    string? AuthorName,
    DateTime CreatedAtUtc);

public static class CaseNoteProjection
{
    public static readonly Expression<Func<Domain.CaseNote, CaseNoteDto>> Value =
        n => new CaseNoteDto(
            n.Id,
            n.CaseId,
            n.Body,
            n.Visibility.ToString(),
            n.AuthorOperatorId,
            n.Author != null ? n.Author.DisplayName : null,
            n.CreatedAtUtc);
}
