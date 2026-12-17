using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Cases;

public sealed record WrapUpRequest(
    string? Summary,
    string? SummaryNote,
    string? SummaryReason,
    string? Outcome,
    string? OutcomeSubstate,
    DateTime? CallbackAtUtc,
    DateTime? AppointmentAtUtc,
    string? ClaimNumber,
    long? CallId,
    string? CallbackNote = null);

/// <summary>
/// A6 / 2 / 3 "Chiudi chiamata": one per-call summary plus an optional, definitive
/// case outcome. Encodes the wireframe state machine:
/// - Ricontatto concordato: open, ToCallBack, agreed callback.
/// - Non raggiunto: open, ToCallBack, optional personal callback, attempt++;
///   at the last attempt it becomes Non canalizzato automatically.
/// - Decisione presa: Canalizzato / Non canalizzato / Non canalizzabile.
/// </summary>
public static class WrapUpCase
{
    private static readonly Dictionary<CallSummary, string> SummaryLabels = new()
    {
        [CallSummary.DecisionTaken] = "Decisione presa",
        [CallSummary.CallbackAgreed] = "Ricontatto concordato",
        [CallSummary.NotReached] = "Non raggiunto",
    };

    private static readonly Dictionary<CallSummaryReason, string> ReasonLabels = new()
    {
        [CallSummaryReason.NoAnswer] = "Nessuna risposta",
        [CallSummaryReason.Busy] = "Occupato",
        [CallSummaryReason.WrongNumber] = "Numero errato",
    };

    public static async Task<IResult> Handle(
        int id,
        WrapUpRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        OperatorWorkState workState,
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

        var entity = await db.Cases
            .Include(x => x.LockedByOperator)
            .SingleOrDefaultAsync(x => x.Id == id && x.InsuranceId == op.InsuranceId, ct);

        if (entity is null)
        {
            return Results.NotFound();
        }

        if (entity.LockedByOperatorId is not null && entity.LockedByOperatorId != op.Id)
        {
            return Results.Problem(
                title: "Case is locked",
                detail: $"{entity.LockedByOperator?.DisplayName ?? "Another operator"} is working on this case.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (entity.Status == CaseStatus.Closed || entity.Outcome is not null)
        {
            return Results.Problem(
                title: "Case is already closed",
                detail: "The case has a definitive outcome.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var errors = new Dictionary<string, string[]>();
        var now = DateTime.UtcNow;

        if (!TryParse(request.Summary, out CallSummary summary))
        {
            errors["summary"] = ["Summary must be DecisionTaken, CallbackAgreed or NotReached."];
        }

        var note = request.SummaryNote?.Trim();
        if (note is { Length: > AppLimits.MaxNoteLength })
        {
            errors["summaryNote"] =
                [$"Note cannot exceed {AppLimits.MaxNoteLength} characters."];
        }

        var callbackAt = Normalize(request.CallbackAtUtc);
        var appointmentAt = Normalize(request.AppointmentAtUtc);
        var claimNumber = request.ClaimNumber?.Trim();
        var callbackNote = request.CallbackNote?.Trim();

        if (claimNumber is { Length: > AppLimits.MaxClaimNumberLength })
        {
            errors["claimNumber"] =
                [$"Claim number cannot exceed {AppLimits.MaxClaimNumberLength} characters."];
        }

        if (callbackNote is { Length: > AppLimits.MaxNoteLength })
        {
            errors["callbackNote"] =
                [$"Callback note cannot exceed {AppLimits.MaxNoteLength} characters."];
        }

        if (callbackAt is not null &&
            callbackAt <= now.AddMinutes(-AppLimits.CallbackFutureGraceMinutes))
        {
            errors["callbackAtUtc"] = ["The callback must be in the future."];
        }

        CallSummaryReason? reason = null;
        CaseOutcome? outcome = null;
        var substate = request.OutcomeSubstate?.Trim();

        if (substate is { Length: > AppLimits.MaxSubstateLength })
        {
            errors["outcomeSubstate"] =
                [$"Substate cannot exceed {AppLimits.MaxSubstateLength} characters."];
        }

        switch (summary)
        {
            case CallSummary.CallbackAgreed:
                if (callbackAt is null)
                {
                    errors["callbackAtUtc"] = ["A callback date and time is required."];
                }
                if (request.Outcome is not null || claimNumber is not null || appointmentAt is not null)
                {
                    errors["outcome"] = ["A callback cannot also set a case outcome."];
                }
                break;

            case CallSummary.NotReached:
                if (!TryParse(request.SummaryReason, out CallSummaryReason parsedReason))
                {
                    errors["summaryReason"] = ["Reason must be NoAnswer, Busy or WrongNumber."];
                }
                else
                {
                    reason = parsedReason;
                }
                if (request.Outcome is not null || claimNumber is not null || appointmentAt is not null)
                {
                    errors["outcome"] = ["A missed call cannot set a case outcome."];
                }
                break;

            case CallSummary.DecisionTaken:
                if (!TryParse(request.Outcome, out CaseOutcome parsedOutcome))
                {
                    errors["outcome"] = ["Outcome must be Channeled, NotChanneled or NotChannelable."];
                }
                else
                {
                    outcome = parsedOutcome;
                }

                if (outcome is CaseOutcome.NotChanneled or CaseOutcome.NotChannelable &&
                    string.IsNullOrWhiteSpace(substate))
                {
                    errors["outcomeSubstate"] = ["Choose a substate for this outcome."];
                }

                if (callbackAt is not null)
                {
                    errors["callbackAtUtc"] = ["A decision cannot also schedule a callback."];
                }
                break;
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // Per-call summary: attach to the given call, or to the most recent call
        // that has not been summarised yet. If there is no call, keep it as a note.
        CallRecord? call = null;
        if (request.CallId is not null)
        {
            call = await db.CallRecords
                .FirstOrDefaultAsync(x => x.Id == request.CallId.Value && x.CaseId == id, ct);
        }

        call ??= await db.CallRecords
            .Where(x => x.CaseId == id && x.Summary == null)
            .OrderByDescending(x => x.StartedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (call is not null)
        {
            call.Summary = summary;
            call.SummaryReason = reason;
            call.SummaryNote = note;
        }
        else
        {
            var reasonText = reason is not null ? $" · {ReasonLabels[reason.Value]}" : string.Empty;
            var body = $"Riepilogo chiamata: {SummaryLabels[summary]}{reasonText}";
            if (!string.IsNullOrWhiteSpace(note))
            {
                body += $". {note}";
            }

            db.CaseNotes.Add(new CaseNote
            {
                CaseId = id,
                AuthorOperatorId = op.Id,
                Body = body,
                Visibility = CaseNoteVisibility.Internal,
                CreatedAtUtc = now,
            });
        }

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var maxAttempts = settings?.DefaultMaxAttempts ?? AppDefaults.MaxAttempts;

        entity.AttemptCount = Math.Min(entity.AttemptCount + 1, maxAttempts);
        entity.UpdatedAtUtc = now;

        // Every wrap-up replaces whatever callback was previously active. The
        // old row is kept as history instead of being overwritten.
        await SupersedeActiveCallbacksAsync(db, id, now, ct);

        switch (summary)
        {
            case CallSummary.CallbackAgreed:
                entity.State = CaseState.ToCallBack;
                AddCallback(db, id, call, op.Id, CallbackKind.Agreed, callbackAt!.Value, callbackNote, now);
                entity.Outcome = null;
                break;

            case CallSummary.NotReached:
                entity.State = CaseState.ToCallBack;

                // "Dopo l'ultimo tentativo il sistema imposta l'esito a Non canalizzato".
                if (entity.AttemptCount >= maxAttempts)
                {
                    entity.State = CaseState.NotChanneled;
                    entity.Outcome = CaseOutcome.NotChanneled;
                    entity.OutcomeSubstate = "Tentativi esauriti";
                    entity.Status = CaseStatus.Closed;
                }
                else if (callbackAt is not null)
                {
                    AddCallback(db, id, call, op.Id, CallbackKind.Mine, callbackAt.Value, callbackNote, now);
                }
                break;

            case CallSummary.DecisionTaken:
                entity.Outcome = outcome;
                entity.OutcomeSubstate = outcome == CaseOutcome.Channeled
                    ? (entity.ClaimStatus == ClaimStatus.Open ? "Sinistro aperto" : "In attesa sinistro")
                    : substate;

                if (outcome == CaseOutcome.Channeled)
                {
                    entity.State = CaseState.Channeled;
                    entity.AppointmentAtUtc = appointmentAt;
                    if (!string.IsNullOrWhiteSpace(claimNumber))
                    {
                        entity.ClaimNumber = claimNumber;
                        entity.ClaimStatus = ClaimStatus.Open;
                        entity.OutcomeSubstate = "Sinistro aperto";
                    }
                    // The case stays open until MyCarSafe completes, but the
                    // operator no longer holds the call-center lock.
                    entity.Status = CaseStatus.InProgress;
                }
                else
                {
                    entity.State = outcome == CaseOutcome.NotChanneled
                        ? CaseState.NotChanneled
                        : CaseState.NotChannelable;
                    entity.Status = CaseStatus.Closed;
                }
                break;
        }

        entity.LockedByOperatorId = null;
        entity.LockedAtUtc = null;

        await db.SaveChangesAsync(ct);
        await workState.EndWrapUpAsync(op.Id, ct);

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == entity.Id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

        return Results.Ok(dto);
    }

    private static async Task SupersedeActiveCallbacksAsync(
        CallCenterDbContext db,
        int caseId,
        DateTime now,
        CancellationToken ct)
    {
        var active = await db.CaseCallbacks
            .Where(x =>
                x.CaseId == caseId &&
                x.SupersededAtUtc == null &&
                x.DeletedAtUtc == null)
            .ToListAsync(ct);

        foreach (var callback in active)
        {
            callback.SupersededAtUtc = now;
        }
    }

    private static void AddCallback(
        CallCenterDbContext db,
        int caseId,
        CallRecord? call,
        int operatorId,
        CallbackKind kind,
        DateTime callbackAtUtc,
        string? note,
        DateTime now)
    {
        db.CaseCallbacks.Add(new CaseCallback
        {
            CaseId = caseId,
            CallId = call?.Id,
            CreatedByOperatorId = operatorId,
            Kind = kind,
            CallbackAtUtc = callbackAtUtc,
            Note = note,
            CreatedAtUtc = now,
        });
    }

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

    private static bool TryParse<TEnum>(string? raw, out TEnum value)
        where TEnum : struct, Enum
    {
        value = default;
        return !string.IsNullOrWhiteSpace(raw) &&
               Enum.TryParse(raw, true, out value) &&
               Enum.IsDefined(value);
    }
}
