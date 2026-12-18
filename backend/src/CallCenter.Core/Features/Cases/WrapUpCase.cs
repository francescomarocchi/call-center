using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Carbodyshops;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Carbodyshops.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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
/// Channeled closes the case with the staged carbodyshop + appointment slot;
/// appointment exclusivity is checked and reserved in a DB transaction.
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

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var maxAttempts = settings?.DefaultMaxAttempts ?? AppDefaults.MaxAttempts;
        var maxDistanceKm =
            settings?.WorkshopMaxDistanceKm ?? AppDefaults.WorkshopMaxDistanceKm;

        NormalizedSlot? selectedSlot = null;
        Carbodyshop? selectedShop = null;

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

                if (outcome == CaseOutcome.Channeled)
                {
                    if (entity.CarbodyshopId is null ||
                        entity.AppointmentStartUtc is null ||
                        entity.AppointmentEndUtc is null ||
                        string.IsNullOrWhiteSpace(entity.AppointmentSlotKey))
                    {
                        errors["carbodyshop"] =
                            ["Select a carbodyshop and an appointment slot before closing the case."];
                    }
                    else if (entity.WorkshopSelectionStale)
                    {
                        errors["appointmentSlot"] =
                            ["The selected carbodyshop or slot is no longer valid. Select it again."];
                    }
                    else
                    {
                        selectedShop = await db.Carbodyshops
                            .Include(x => x.Insurances)
                            .SingleOrDefaultAsync(x => x.Id == entity.CarbodyshopId.Value, ct);

                        if (selectedShop is null || !selectedShop.IsActive)
                        {
                            errors["carbodyshop"] =
                                ["The selected carbodyshop no longer exists or is inactive."];
                        }
                        else if (selectedShop.Insurances.All(x => x.InsuranceId != entity.InsuranceId))
                        {
                            errors["carbodyshop"] =
                                ["The selected carbodyshop no longer works with this insurance company."];
                        }
                        else if (!CarbodyshopSlots.TryParse(
                                     selectedShop.SlotsJson,
                                     out var slotsDefinition,
                                     out _) ||
                                 slotsDefinition is null)
                        {
                            errors["appointmentSlot"] =
                                ["The selected carbodyshop has no valid appointment slots."];
                        }
                        else
                        {
                            var stagedStart = CarbodyshopSlots.NormalizeUtc(entity.AppointmentStartUtc.Value);
                            var stagedEnd = CarbodyshopSlots.NormalizeUtc(entity.AppointmentEndUtc.Value);
                            selectedSlot = slotsDefinition.Slots.FirstOrDefault(
                                x =>
                                    x.Key == entity.AppointmentSlotKey &&
                                    x.StartUtc == stagedStart &&
                                    x.EndUtc == stagedEnd);

                            if (selectedSlot is null)
                            {
                                errors["appointmentSlot"] =
                                    ["The selected appointment slot is no longer available. Choose another slot."];
                            }
                            else if (selectedSlot.StartUtc <= now)
                            {
                                errors["appointmentSlot"] =
                                    ["The selected appointment slot is in the past. Choose another slot."];
                            }
                            else if (entity.WorkshopDistanceKm is null ||
                                     entity.WorkshopDistanceKm > maxDistanceKm)
                            {
                                errors["carbodyshop"] =
                                    [$"The selected carbodyshop is outside the {maxDistanceKm} km limit."];
                            }
                        }
                    }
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

        var bookingChanneled = summary == CallSummary.DecisionTaken && outcome == CaseOutcome.Channeled;
        IDbContextTransaction? transaction = null;
        if (db.Database.IsRelational())
        {
            transaction = await db.Database.BeginTransactionAsync(ct);
        }

        try
        {
            if (bookingChanneled)
            {
                var booked = await AppointmentBooking.TryBookAsync(
                    db,
                    entity.CarbodyshopId!.Value,
                    entity.Id,
                    entity.AppointmentSlotKey!,
                    entity.AppointmentStartUtc!.Value,
                    entity.AppointmentEndUtc!.Value,
                    now,
                    ct);

                if (!booked)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(ct);
                    }
                    return SlotConflict();
                }
            }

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
                        ClearStagedSelection(entity);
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
                        entity.AppointmentAtUtc = selectedSlot!.StartUtc;
                        entity.AppointmentStartUtc = selectedSlot.StartUtc;
                        entity.AppointmentEndUtc = selectedSlot.EndUtc;
                        entity.AppointmentSlotKey = selectedSlot.Key;
                        if (!string.IsNullOrWhiteSpace(claimNumber))
                        {
                            entity.ClaimNumber = claimNumber;
                            entity.ClaimStatus = ClaimStatus.Open;
                            entity.OutcomeSubstate = "Sinistro aperto";
                        }
                        // The selected appointment means the case is closed and can
                        // flow to the carbodyshop. Closed cases are immutable.
                        entity.Status = CaseStatus.Closed;
                    }
                    else
                    {
                        entity.State = outcome == CaseOutcome.NotChanneled
                            ? CaseState.NotChanneled
                            : CaseState.NotChannelable;
                        entity.Status = CaseStatus.Closed;
                        ClearStagedSelection(entity);
                    }
                    break;
            }

            entity.LockedByOperatorId = null;
            entity.LockedAtUtc = null;

            await db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }
        }
        catch (AppointmentSlotConflictException)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(ct);
            }
            return SlotConflict();
        }
        catch (DbUpdateException ex) when (bookingChanneled && IsDuplicateKey(ex))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(ct);
            }
            DetachPendingAppointments(db);
            await db.Entry(entity).ReloadAsync(ct);
            return SlotConflict();
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(ct);
            }
            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        await workState.EndWrapUpAsync(op.Id, ct);

        var dto = await db.Cases
            .AsNoTracking()
            .Where(x => x.Id == entity.Id)
            .Select(CaseProjection.Value)
            .SingleAsync(ct);

        return Results.Ok(dto);
    }

    private static IResult SlotConflict() =>
        Results.Problem(
            title: "Appointment slot conflict",
            detail: "The selected appointment slot overlaps an existing booking. Choose another slot.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "slot_overlap" });

    private static void DetachPendingAppointments(CallCenterDbContext db)
    {
        foreach (var entry in db.ChangeTracker
                     .Entries<CarbodyshopAppointment>()
                     .Where(x => x.State == EntityState.Added)
                     .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private static bool IsDuplicateKey(DbUpdateException ex)
    {
        var text = ex.InnerException?.Message ?? ex.Message;
        return text.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("1062", StringComparison.Ordinal) ||
               text.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
    }

    private static void ClearStagedSelection(CaseFile entity)
    {
        entity.CarbodyshopId = null;
        entity.WorkshopName = null;
        entity.WorkshopAddress = null;
        entity.WorkshopDistanceKm = null;
        entity.WorkshopDurationMinutes = null;
        entity.AppointmentAtUtc = null;
        entity.AppointmentStartUtc = null;
        entity.AppointmentEndUtc = null;
        entity.AppointmentSlotKey = null;
        entity.WorkshopSelectionStale = false;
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
