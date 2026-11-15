using CallCenter.Api.Domain;
using CallCenter.Api.Infrastructure.Persistence;
using CallCenter.Api.Infrastructure.Realtime;
using CallCenter.Api.Infrastructure.Telephony;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Infrastructure.Callflow;

public sealed class CallflowValidationException(string message) : Exception(message);

public sealed record CallflowCaller(string? Number, string? Name);

public sealed record CallflowRegisterRequest(
    string? CallflowCallId,
    DateTime? StartedAt,
    string? Direction,
    CallflowCaller? Caller,
    string? Did,
    string? IdempotencyKey,
    string? PartnerHint,
    string? CaseHint);

public sealed record CallflowTarget(string? Type, string? Value);

public sealed record CallflowEventRequest(
    string? Event,
    CallflowTarget? Target,
    string? Reason,
    DateTime? At);

public sealed record CallflowEndRequest(string? Reason, DateTime? EndedAt);

/// <summary>
/// The contract the 3CX Call Script uses:
/// register -> get decision -> report events -> end.
/// It reuses the same routing resolver as the Call Control path.
/// </summary>
public sealed class CallflowService(
    IServiceScopeFactory scopes,
    RoutingResolver resolver,
    RealtimeConnections realtime,
    IncomingCallRegistry registry,
    IOptions<CallflowOptions> callflowOptions,
    IOptions<TelephonyOptions> telephonyOptions,
    ILogger<CallflowService> logger)
{
    public bool IsAuthorized(HttpContext context)
    {
        var expected = callflowOptions.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(expected))
        {
            return true;
        }

        var provided = context.Request.Headers["X-Callflow-Key"].FirstOrDefault();
        return string.Equals(provided, expected, StringComparison.Ordinal);
    }

    public async Task<CallflowSession> RegisterAsync(
        CallflowRegisterRequest request,
        CancellationToken ct)
    {
        var callflowCallId = request.CallflowCallId?.Trim();
        if (string.IsNullOrWhiteSpace(callflowCallId))
        {
            throw new CallflowValidationException("callflowCallId is required.");
        }

        var number = request.Caller?.Number?.Trim();
        if (string.IsNullOrWhiteSpace(number))
        {
            throw new CallflowValidationException("caller.number is required.");
        }

        var did = request.Did?.Trim() ?? string.Empty;
        var receivedAt = DateTime.UtcNow;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();

        // Idempotent by the script's call id: a retried POST must not create a
        // second session, record or notification.
        var existing = await db.CallflowSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.CallflowCallId == callflowCallId, ct);
        if (existing is not null)
        {
            return existing;
        }

        var resolution = await resolver.ResolveAsync(number, ct);
        var session = new CallflowSession
        {
            Id = Guid.NewGuid(),
            CallflowCallId = callflowCallId,
            CallerNumber = number,
            CallerName = string.IsNullOrWhiteSpace(request.Caller?.Name) ? null : request.Caller.Name.Trim(),
            Did = did,
            Status = "Decided",
            ReasonCode = resolution.Reason,
            CaseId = resolution.Case?.Id,
            InsuranceId = resolution.Case?.InsuranceId,
            OperatorId = resolution.Operator?.Id,
            Extension = resolution.Operator?.Extension,
            ReceivedAtUtc = receivedAt,
            DecidedAtUtc = receivedAt
        };

        if (resolution.Case is not null)
        {
            var startedAt = ToUtc(request.StartedAt) ?? receivedAt;
            var record = new CallRecord
            {
                CaseId = resolution.Case.Id,
                InsuranceId = resolution.Case.InsuranceId,
                OperatorId = resolution.Operator?.Id,
                Direction = CallDirection.Inbound,
                Status = CallLifecycle.Dialing,
                Phone = number,
                Extension = resolution.Operator?.Extension ?? string.Empty,
                StartedAtUtc = startedAt,
                CreatedAtUtc = receivedAt,
                UpdatedAtUtc = receivedAt
            };
            db.CallRecords.Add(record);
            await db.SaveChangesAsync(ct);
            session.CallRecordId = record.Id;
        }

        db.CallflowSessions.Add(session);
        await db.SaveChangesAsync(ct);

        if (resolution.Operator is not null
            && !string.IsNullOrWhiteSpace(resolution.Operator.Extension))
        {
            var view = new IncomingCallView(
                ParticipantId: 0,
                CallId: 0,
                Phone: number,
                CallerName: session.CallerName ?? number,
                Did: did,
                Status: "Ringing",
                AtUtc: receivedAt,
                CaseId: resolution.Case?.Id,
                ExternalRef: resolution.Case?.ExternalRef,
                FirstName: resolution.Case?.FirstName,
                LastName: resolution.Case?.LastName,
                TaxCode: resolution.Case?.TaxCode,
                OperatorId: resolution.Operator.Id,
                OperatorName: resolution.Operator.DisplayName,
                Extension: resolution.Operator.Extension,
                Reason: resolution.Reason,
                InteractionId: session.Id);

            registry.Set(view);
            await realtime.SendToOperatorAsync(
                resolution.Operator.Id,
                new { type = "incoming-call", call = view },
                ct);
        }

        logger.LogInformation(
            "Callflow {CallflowCallId}: {Phone} -> {Reason} (operator {OperatorId}, extension {Extension}).",
            callflowCallId,
            number,
            resolution.Reason,
            resolution.Operator?.Id,
            resolution.Operator?.Extension);

        return session;
    }

    public async Task<CallflowSession?> FindAsync(Guid interactionId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        return await db.CallflowSessions
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == interactionId, ct);
    }

    public object BuildDecision(CallflowSession session)
    {
        var timeout = callflowOptions.Value.TargetTimeoutSec;
        var fallback = telephonyOptions.Value.FallbackExtension?.Trim();
        var hasOperator = !string.IsNullOrWhiteSpace(session.Extension);

        var targetValue = hasOperator
            ? session.Extension
            : string.IsNullOrWhiteSpace(fallback) ? null : fallback;

        var targets = targetValue is null
            ? Array.Empty<object>()
            : new object[] { new { type = "extension", value = targetValue, timeoutSec = timeout } };

        var fallbackTarget = hasOperator && !string.IsNullOrWhiteSpace(fallback)
            ? new { type = "extension", value = fallback }
            : null;

        return new
        {
            decisionId = $"dec_{session.Id:N}",
            interactionId = session.Id,
            action = targets.Length > 0 ? "route" : "reject",
            targets,
            fallback = fallbackTarget,
            reasonCode = session.ReasonCode,
            ttlSec = callflowOptions.Value.DecisionTtlSec
        };
    }

    public Task<bool> ReportEventAsync(
        Guid interactionId,
        CallflowEventRequest request,
        CancellationToken ct) =>
        ApplyEventAsync(interactionId, request.Event, request.Reason, request.At, ct);

    public Task<bool> EndAsync(
        Guid interactionId,
        CallflowEndRequest request,
        CancellationToken ct) =>
        ApplyEventAsync(interactionId, "call_ended", request.Reason, request.EndedAt, ct);

    private async Task<bool> ApplyEventAsync(
        Guid interactionId,
        string? eventName,
        string? reason,
        DateTime? at,
        CancellationToken ct)
    {
        var normalized = eventName?.Trim().ToLowerInvariant() ?? string.Empty;
        var atUtc = ToUtc(at) ?? DateTime.UtcNow;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
        var session = await db.CallflowSessions
            .SingleOrDefaultAsync(x => x.Id == interactionId, ct);

        if (session is null)
        {
            return false;
        }

        CallRecord? record = null;
        if (session.CallRecordId is long recordId)
        {
            record = await db.CallRecords.SingleOrDefaultAsync(x => x.Id == recordId, ct);
        }

        var ended = false;
        var statusChanged = true;

        switch (normalized)
        {
            case "route_attempt":
            case "route_succeeded":
                session.Status = "Routed";
                if (record is not null)
                {
                    record.Status = CallLifecycle.Ringing;
                }
                break;

            case "fallback_used":
                session.Status = "Routed";
                session.ReasonCode = "FALLBACK";
                if (record is not null)
                {
                    record.Status = CallLifecycle.Ringing;
                }
                break;

            case "answered":
            case "connected":
                session.Status = "Active";
                if (record is not null)
                {
                    record.Status = CallLifecycle.Active;
                    record.AnsweredAtUtc ??= atUtc;
                }
                break;

            case "route_failed":
                session.Status = "Failed";
                session.EndReason = reason;
                if (record is not null)
                {
                    record.Status = CallLifecycle.Failed;
                    record.Error = Truncate(reason);
                }
                break;

            case "caller_hangup":
            case "call_ended":
            case "ended":
                ended = true;
                session.Status = "Ended";
                session.EndedAtUtc = atUtc;
                session.EndReason = reason;
                if (record is not null)
                {
                    record.Status = CallLifecycle.Ended;
                    record.EndedAtUtc = atUtc;
                    record.DurationSeconds = record.AnsweredAtUtc is null
                        ? 0
                        : (int)Math.Max(0, (atUtc - record.AnsweredAtUtc.Value).TotalSeconds);
                }
                break;

            case "error":
                session.Status = "Failed";
                session.EndReason = reason;
                if (record is not null)
                {
                    record.Status = CallLifecycle.Failed;
                    record.Error = Truncate(reason);
                }
                break;

            default:
                statusChanged = false;
                break;
        }

        if (record is not null)
        {
            record.UpdatedAtUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);

        if (session.OperatorId is int operatorId && (ended || statusChanged))
        {
            if (ended)
            {
                registry.RemoveByInteraction(session.Id);
                await realtime.SendToOperatorAsync(
                    operatorId,
                    new
                    {
                        type = "call-ended",
                        interactionId = session.Id,
                        recordId = session.CallRecordId,
                        caseId = session.CaseId,
                        durationSeconds = record?.DurationSeconds ?? 0,
                        direction = nameof(CallDirection.Inbound)
                    },
                    ct);
            }
            else
            {
                await realtime.SendToOperatorAsync(
                    operatorId,
                    new
                    {
                        type = "call-state",
                        interactionId = session.Id,
                        recordId = session.CallRecordId,
                        status = record?.Status.ToString() ?? session.Status
                    },
                    ct);
            }
        }

        return true;
    }

    private static DateTime? ToUtc(DateTime? value) =>
        value is null
            ? null
            : value.Value.Kind == DateTimeKind.Utc
                ? value.Value
                : value.Value.ToUniversalTime();

    private static string? Truncate(string? value) =>
        value is { Length: > 500 } ? value[..500] : value;
}
