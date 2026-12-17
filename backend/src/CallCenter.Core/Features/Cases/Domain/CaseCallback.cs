using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Calls.Domain;

namespace CallCenter.Core.Features.Cases.Domain;

/// <summary>
/// One callback scheduled for a case. Callbacks are append-only: a new wrap-up
/// supersedes the previous active entry instead of overwriting it, so the case
/// keeps the full callback history while only the latest active entry is shown.
/// </summary>
public sealed class CaseCallback
{
    public long Id { get; set; }

    public int CaseId { get; set; }
    public CaseFile Case { get; set; } = null!;

    public long? CallId { get; set; }
    public CallRecord? Call { get; set; }

    /// <summary>Operator who scheduled this callback.</summary>
    public int? CreatedByOperatorId { get; set; }
    public Operator? CreatedByOperator { get; set; }

    public CallbackKind Kind { get; set; }
    public DateTime CallbackAtUtc { get; set; }
    public string? Note { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>
    /// Set when a later wrap-up replaces this callback. Superseded entries stay
    /// in the table as history but are no longer shown as the active callback.
    /// </summary>
    public DateTime? SupersededAtUtc { get; set; }

    /// <summary>
    /// Set when the operator logically deletes this callback. The row stays in
    /// the history but is no longer active.
    /// </summary>
    public DateTime? DeletedAtUtc { get; set; }

    public int? DeletedByOperatorId { get; set; }
    public Operator? DeletedByOperator { get; set; }
}
