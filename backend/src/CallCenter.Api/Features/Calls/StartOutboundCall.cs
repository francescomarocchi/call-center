using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Settings.Domain;
using CallCenter.Api.Features.Shared.Domain;
using CallCenter.Api.Features.Auth.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Calls.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Calls;

public sealed record StartOutboundCallRequest(int CaseId);

public static class StartOutboundCall
{
    public static async Task<IResult> Handle(
        StartOutboundCallRequest request,
        CallCenterDbContext db,
        ICurrentUser user,
        OutboundCallService outbound,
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

        var extension = await db.OperatorExtensions
            .Where(x => x.OperatorId == op.Id && x.ValidToUtc == null)
            .OrderByDescending(x => x.ValidFromUtc)
            .Select(x => x.Extension)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(extension))
        {
            return Results.Problem(
                title: "No extension",
                detail: "Set your current extension before placing a call.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var caseFile = await db.Cases
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Id == request.CaseId && x.InsuranceId == op.InsuranceId,
                ct);

        if (caseFile is null)
        {
            return Results.NotFound();
        }

        if (caseFile.Status == CaseStatus.Closed)
        {
            return Results.Problem(
                title: "Case is closed",
                detail: "Reopen the case before calling the customer.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (caseFile.LockedByOperatorId is not null && caseFile.LockedByOperatorId != op.Id)
        {
            return Results.Problem(
                title: "Case is locked",
                detail: "Another operator is working on this case.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (caseFile.Outcome is not null)
        {
            return Results.Problem(
                title: "Case already decided",
                detail: "The case has a definitive outcome.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var maxAttempts = settings?.DefaultMaxAttempts ?? AppDefaults.MaxAttempts;
        if (caseFile.AttemptCount >= maxAttempts)
        {
            return Results.Problem(
                title: "No attempts left",
                detail: "The maximum number of attempts has been reached.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var windowError = CallWindowError(settings);
        if (windowError is not null)
        {
            return Results.Problem(
                title: "Outside call window",
                detail: windowError,
                statusCode: StatusCodes.Status409Conflict);
        }

        try
        {
            var record = await outbound.StartAsync(op, extension, caseFile, ct);
            return Results.Accepted($"/api/calls/{record.Id}", new
            {
                id = record.Id,
                caseId = caseFile.Id,
                phone = record.Phone,
                extension = record.Extension,
                status = record.Status.ToString(),
                startedAtUtc = record.StartedAtUtc
            });
        }
        catch (Exception ex)
        {
            return Results.Problem(
                title: "Outbound call failed",
                detail: ex.Message,
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    private static string? CallWindowError(AppSettings? settings)
    {
        if (settings is { CallWindowEnabled: false })
        {
            return null;
        }

        var start = settings?.CallWindowStartHour ?? AppDefaults.CallWindowStartHour;
        var end = settings?.CallWindowEndHour ?? AppDefaults.CallWindowEndHour;
        var timeZoneId = settings?.CallWindowTimeZone ?? "Europe/Rome";

        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            timeZone = TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            timeZone = TimeZoneInfo.Utc;
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, timeZone);
        if (local.Hour < start || local.Hour >= end)
        {
            return $"Le chiamate sono consentite dalle {start:00}:00 alle {end:00}:00.";
        }

        return null;
    }
}
