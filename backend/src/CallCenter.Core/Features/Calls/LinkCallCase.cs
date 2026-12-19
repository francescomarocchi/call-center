using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Calls.Infrastructure;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.Realtime;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Calls;

public sealed record LinkCallCaseRequest(int CaseId);

/// <summary>
/// PUT /api/calls/{id}/case — links the operator's live inbound call to a case.
///
/// The operator may attach a case while the call is ringing or in progress, or
/// change it if the wrong one was selected. The case must belong to the current
/// insurance, be open and match the caller's phone number: the UI is a
/// convenience, the server is the guard.
/// </summary>
public static class LinkCallCase
{
    private static readonly CallLifecycle[] EndedStatuses =
    [
        CallLifecycle.Ended,
        CallLifecycle.Failed
    ];

    public static async Task<IResult> Handle(
        long id,
        LinkCallCaseRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        IRealtimePublisher realtime,
        IInboundCallTracker inboundTracker,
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

        var record = await db.CallRecords
            .SingleOrDefaultAsync(x => x.Id == id
                && x.OperatorId == op.Id
                && x.InsuranceId == op.InsuranceId, ct);

        if (record is null)
        {
            return Results.NotFound();
        }

        if (record.Direction != CallDirection.Inbound)
        {
            return Results.Problem(
                title: "Call cannot be linked",
                detail: "Only inbound calls are linked to a case after the fact.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (EndedStatuses.Contains(record.Status) || record.EndedAtUtc is not null)
        {
            return Results.Problem(
                title: "Call has ended",
                detail: "The call must be ringing or in progress to be linked.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var caseRow = await db.Cases
            .SingleOrDefaultAsync(x => x.Id == request.CaseId && x.InsuranceId == op.InsuranceId, ct);

        if (caseRow is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["caseId"] = ["Case not found or not eligible for this insurance."]
            });
        }

        if (caseRow.Status == CaseStatus.Closed)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "Reopen the case before linking a call to it.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (!SamePhoneNumber(record.Phone, caseRow.Phone))
        {
            return Results.Problem(
                title: "Caller number does not match the case",
                detail: $"The caller {record.Phone} does not match the case phone {caseRow.Phone}.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (record.CaseId == caseRow.Id)
        {
            return Results.Ok(await ProjectAsync(db, record.Id, ct));
        }

        record.CaseId = caseRow.Id;
        record.UpdatedAtUtc = DateTime.UtcNow;

        // Mirror the consent flow: a selected case with no owner is taken by the
        // operator who answered. Cases owned by someone else keep their owner.
        if (caseRow.AssignedOperatorId is null)
        {
            caseRow.AssignedOperatorId = op.Id;
            if (caseRow.Status == CaseStatus.New)
            {
                caseRow.Status = CaseStatus.Assigned;
            }
            caseRow.UpdatedAtUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);

        await inboundTracker.SetCaseAsync(record.Id, caseRow.Id, ct);

        await realtime.SendToOperatorAsync(
            op.Id,
            new
            {
                type = "call-case-linked",
                recordId = record.Id,
                caseId = caseRow.Id,
                externalRef = caseRow.ExternalRef,
                firstName = caseRow.FirstName,
                lastName = caseRow.LastName,
                taxCode = caseRow.TaxCode
            },
            ct);

        return Results.Ok(await ProjectAsync(db, record.Id, ct));
    }

    /// <summary>
    /// Same normalization the routing resolver uses: compare the last 10 digits
    /// so country-prefix and formatting differences do not break matching.
    /// </summary>
    internal static bool SamePhoneNumber(string? caller, string? casePhone)
    {
        var callerDigits = RoutingResolver.Digits(caller ?? string.Empty);
        var caseDigits = RoutingResolver.Digits(casePhone ?? string.Empty);

        if (callerDigits.Length < AppLimits.PhoneMatchMinimumDigits ||
            caseDigits.Length < AppLimits.PhoneMatchMinimumDigits)
        {
            return false;
        }

        var suffix = callerDigits.Length > AppLimits.PhoneMatchSuffixDigits
            ? callerDigits[^AppLimits.PhoneMatchSuffixDigits..]
            : callerDigits;
        return caseDigits.EndsWith(suffix, StringComparison.Ordinal);
    }

    private static Task<CallRecordDto> ProjectAsync(
        CallCenterDbContext db,
        long recordId,
        CancellationToken ct) =>
        db.CallRecords
            .AsNoTracking()
            .Where(x => x.Id == recordId)
            .Select(CallRecordProjection.Value)
            .SingleAsync(ct);
}
