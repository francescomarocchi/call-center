using System.Collections.Concurrent;
using System.Text.Json;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using CallCenter.Api.Features.Settings.Infrastructure;
using CallCenter.Api.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Calls.Infrastructure;

/// <summary>
/// After a consent is accepted, watches the shared ActiveCalls snapshot for the
/// operator's extension until the call disappears, updating the call ledger
/// (Ringing/Active/Held/Ended), the busy state and the UI. This is what makes
/// inbound consent calls appear in the "Chiamate" page.
/// </summary>
public sealed class InboundCallTracker(
    IServiceScopeFactory scopes,
    ITelephonyGateway gateway,
    ActiveCallsMonitor activeCalls,
    RealtimeConnections realtime,
    IncomingCallRegistry registry,
    OperatorWorkState workState,
    RuntimeSettings runtime,
    IHostApplicationLifetime lifetime,
    ILogger<InboundCallTracker> logger)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AppearanceGrace = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MaxDuration = TimeSpan.FromHours(3);

    private readonly ConcurrentDictionary<Guid, Tracker> _trackers = new();

    public void Start(
        Guid interactionId,
        long recordId,
        int operatorId,
        string extension,
        string phone,
        int? caseId)
    {
        var tracker = new Tracker(
            interactionId,
            recordId,
            operatorId,
            extension,
            phone,
            caseId,
            DateTime.UtcNow);

        if (!_trackers.TryAdd(interactionId, tracker))
        {
            return;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
        _ = Task.Run(() => TrackAsync(tracker, cts.Token), CancellationToken.None);
    }

    /// <summary>
    /// Keeps the tracker in sync when the operator links an in-progress call to
    /// a case, so the final `call-ended` event carries the updated reference.
    /// </summary>
    public void SetCase(long recordId, int caseId)
    {
        foreach (var tracker in _trackers.Values.Where(x => x.RecordId == recordId))
        {
            tracker.CaseId = caseId;
        }
    }

    private async Task TrackAsync(Tracker tracker, CancellationToken ct)
    {
        using var lease = activeCalls.Subscribe();
        var seen = false;
        var failed = false;
        var loggedDiagnostic = false;
        var answeredAt = (DateTime?)null;
        var lastStatus = string.Empty;
        long? callId = null;

        try
        {
            while (!ct.IsCancellationRequested
                && DateTime.UtcNow - tracker.StartedAt < MaxDuration)
            {
                await Task.Delay(PollInterval, ct);

                var (call, details) = await ResolveCallAsync(tracker, ct);
                if (call is null
                    && !loggedDiagnostic
                    && DateTime.UtcNow - tracker.StartedAt > TimeSpan.FromSeconds(5))
                {
                    loggedDiagnostic = true;
                    logger.LogInformation(
                        "No active-call match on {Extension} for {Phone} after 5s: {Details}.",
                        tracker.Extension,
                        tracker.Phone,
                        details);
                }

                if (call is null)
                {
                    if (seen)
                    {
                        break;
                    }

                    if (DateTime.UtcNow - tracker.StartedAt > AppearanceGrace)
                    {
                        failed = true;
                        break;
                    }

                    continue;
                }

                seen = true;
                callId ??= call.CallId;

                var status = call.Status;
                if (status == CallLifecycle.Active && answeredAt is null)
                {
                    answeredAt = call.EstablishedAt ?? DateTime.UtcNow;
                }

                if (status.ToString() != lastStatus)
                {
                    lastStatus = status.ToString();
                    await UpdateRecordAsync(
                        tracker.RecordId,
                        status,
                        answeredAt,
                        null,
                        null,
                        callId,
                        null,
                        ct);

                    await realtime.SendToOperatorAsync(
                        tracker.OperatorId,
                        new
                        {
                            type = "call-state",
                            interactionId = tracker.InteractionId,
                            recordId = tracker.RecordId,
                            status = lastStatus,
                            rawStatus = call.RawStatus
                        },
                        ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
        catch (Exception ex)
        {
            failed = true;
            logger.LogWarning(ex, "Inbound tracker failed for interaction {InteractionId}.", tracker.InteractionId);
        }
        finally
        {
            var endedAt = DateTime.UtcNow;
            var duration = answeredAt is null
                ? 0
                : (int)Math.Max(0, (endedAt - answeredAt.Value).TotalSeconds);

            await UpdateRecordAsync(
                tracker.RecordId,
                failed ? CallLifecycle.Failed : CallLifecycle.Ended,
                answeredAt,
                endedAt,
                duration,
                callId,
                failed ? "La chiamata non è comparsa sull'interno dell'operatore." : null,
                CancellationToken.None);

            registry.RemoveByInteraction(tracker.InteractionId);

            await realtime.SendToOperatorAsync(
                tracker.OperatorId,
                new
                {
                    type = "call-ended",
                    interactionId = tracker.InteractionId,
                    recordId = tracker.RecordId,
                    caseId = tracker.CaseId,
                    durationSeconds = duration,
                    direction = nameof(CallDirection.Inbound)
                },
                CancellationToken.None);

            await realtime.SendToOperatorAsync(
                tracker.OperatorId,
                new { type = "call-dismissed", interactionId = tracker.InteractionId },
                CancellationToken.None);

            _trackers.TryRemove(tracker.InteractionId, out _);

            if (!failed && !ct.IsCancellationRequested && tracker.CaseId is not null)
            {
                workState.BeginWrapUp(
                    tracker.OperatorId,
                    TimeSpan.FromSeconds(runtime.WrapUpSeconds));
            }

            logger.LogInformation(
                "Inbound interaction {InteractionId} on {Extension}: {Status}, duration {Duration}s.",
                tracker.InteractionId,
                tracker.Extension,
                failed ? "failed" : "ended",
                duration);
        }
    }

    private async Task<(TrackedCall? Call, string Details)> ResolveCallAsync(
        Tracker tracker,
        CancellationToken ct)
    {
        if (activeCalls.TryGetFresh(out var active))
        {
            var match = ActiveCallsService.Find(active, tracker.Extension, tracker.Phone);
            if (match is not null)
            {
                // Pin the first active-call id: when the caller calls again
                // immediately, the previous tracker must end instead of
                // following the new call.
                if (tracker.ActiveCallId is long expected && match.Id != expected)
                {
                    return (null, $"xapi call id={match.Id} is not the tracked call id={expected}");
                }

                tracker.ActiveCallId ??= match.Id;
                return (
                    new TrackedCall(
                        MapStatus(match.Status),
                        match.Status,
                        match.Id,
                        match.EstablishedAt),
                    $"xapi id={match.Id} caller={match.Caller} callee={match.Callee} status={match.Status}");
            }

            return (null, "xapi ActiveCalls returned no match");
        }

        JsonElement? response;
        try
        {
            response = await gateway.RequestAsync(
                $"/callcontrol/{tracker.Extension}/participants",
                null,
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(
                ex,
                "Inbound tracker could not read participants on {Extension}.",
                tracker.Extension);
            return (null, "callcontrol query failed");
        }

        var participant = FindParticipant(response, tracker.Extension, tracker.Phone);
        if (participant is null)
        {
            var visible = ParseParticipants(response, tracker.Extension);
            return (
                null,
                $"callcontrol returned {visible.Count} legs: " +
                string.Join("; ", visible.Select(x =>
                    $"id={x.Id} status={x.Status} partyDn={x.PartyDn} caller={x.CallerId} callid={x.CallId}")));
        }

        if (tracker.ActiveCallId is long expectedCallId
            && participant.CallId is long participantCallId
            && participantCallId != expectedCallId)
        {
            return (null, $"callcontrol callid={participantCallId} is not the tracked callid={expectedCallId}");
        }

        return (
            new TrackedCall(
                MapStatus(participant.Status),
                participant.Status,
                participant.CallId,
                null),
            $"callcontrol id={participant.Id} status={participant.Status} caller={participant.CallerId}");
    }

    private async Task UpdateRecordAsync(
        long recordId,
        CallLifecycle status,
        DateTime? answeredAt,
        DateTime? endedAt,
        int? duration,
        long? callId,
        string? error,
        CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
            var record = await db.CallRecords.SingleOrDefaultAsync(x => x.Id == recordId, ct);
            if (record is null)
            {
                return;
            }

            record.Status = status;
            if (answeredAt is not null)
            {
                record.AnsweredAtUtc ??= answeredAt;
            }
            if (endedAt is not null)
            {
                record.EndedAtUtc = endedAt;
            }
            if (duration is not null)
            {
                record.DurationSeconds = duration;
            }
            if (callId is not null)
            {
                record.ThreeCxCallId ??= callId;
            }
            if (error is not null)
            {
                record.Error = error.Length > 500 ? error[..500] : error;
            }
            record.UpdatedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not update inbound call record {RecordId}.", recordId);
        }
    }

    private static Participant? FindParticipant(
        JsonElement? response,
        string extension,
        string phone)
    {
        var participants = ParseParticipants(response, extension);
        if (participants.Count == 0)
        {
            return null;
        }

        var digits = Digits(phone);
        var matching = participants.FirstOrDefault(x => SameNumber(x.CallerId, digits));
        if (matching is not null)
        {
            return matching;
        }

        // Some 3CX configurations reformat or omit party_caller_id. If the
        // extension has a leg, track it rather than failing the whole call.
        return participants.Count > 0 ? participants[0] : null;
    }

    private static List<Participant> ParseParticipants(JsonElement? response, string extension)
    {
        var result = new List<Participant>();
        if (response is not { ValueKind: JsonValueKind.Array } entries)
        {
            return result;
        }

        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("dn", out var dn)
                || dn.ValueKind != JsonValueKind.String
                || !string.Equals(dn.GetString(), extension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!entry.TryGetProperty("participants", out var participants)
                || participants.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var participant in participants.EnumerateArray())
            {
                if (participant.TryGetProperty("id", out var idElement)
                    && idElement.TryGetInt32(out var id))
                {
                    result.Add(new Participant(
                        id,
                        ReadString(participant, "status"),
                        ReadString(participant, "party_dn"),
                        ReadString(participant, "party_caller_id"),
                        ReadLong(participant, "callid")));
                }
            }
        }

        return result;
    }

    private static CallLifecycle MapStatus(string? status) =>
        status?.ToLowerInvariant() switch
        {
            "connected" or "answered" or "talking" or "established" => CallLifecycle.Active,
            "hold" or "held" => CallLifecycle.Held,
            "ringing" => CallLifecycle.Ringing,
            _ => CallLifecycle.Dialing
        };

    private static string Digits(string? value) =>
        new((value ?? string.Empty).Where(char.IsDigit).ToArray());

    private static bool SameNumber(string? value, string expectedDigits)
    {
        var actual = Digits(value);
        if (actual.Length == 0 || expectedDigits.Length == 0)
        {
            return false;
        }

        var length = Math.Min(10, Math.Min(actual.Length, expectedDigits.Length));
        return actual.EndsWith(expectedDigits[^length..], StringComparison.Ordinal);
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? ReadLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;

    private sealed record TrackedCall(
        CallLifecycle Status,
        string? RawStatus,
        long? CallId,
        DateTime? EstablishedAt);

    private sealed record Participant(
        int Id,
        string? Status,
        string? PartyDn,
        string? CallerId,
        long? CallId);

    private sealed class Tracker(
        Guid interactionId,
        long recordId,
        int operatorId,
        string extension,
        string phone,
        int? caseId,
        DateTime startedAt)
    {
        public Guid InteractionId { get; } = interactionId;
        public long RecordId { get; } = recordId;
        public int OperatorId { get; } = operatorId;
        public string Extension { get; } = extension;
        public string Phone { get; } = phone;
        public int? CaseId { get; set; } = caseId;
        public DateTime StartedAt { get; } = startedAt;
        public long? ActiveCallId { get; set; }
    }
}
