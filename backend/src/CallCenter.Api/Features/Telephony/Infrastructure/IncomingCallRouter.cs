using System.Text.Json;
using CallCenter.Api.Domain;
using CallCenter.Api.Infrastructure.Persistence;
using CallCenter.Api.Infrastructure.Realtime;
using CallCenter.Api.Infrastructure.Telephony;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Infrastructure.Telephony;

/// <summary>
/// Turns an incoming Call Control participant into a routing decision:
/// caller phone -> open case -> case owner (or pool) -> current extension,
/// then executes `routeto` and notifies the operator over /ws.
/// </summary>
public sealed class IncomingCallRouter(
    IServiceScopeFactory scopes,
    ITelephonyGateway gateway,
    RealtimeConnections realtime,
    IncomingCallRegistry registry,
    RoutingResolver resolver,
    IOptions<TelephonyOptions> options,
    ILogger<IncomingCallRouter> logger)
{
    private const int LookupThrottleMs = 1_000;

    private readonly Dictionary<int, IncomingState> _incoming = new();
    private readonly Dictionary<int, RoutedState> _routed = new();
    private readonly Dictionary<int, DateTime> _lastLookup = new();

    public async Task OnParticipantUpsertedAsync(string dn, int participantId, CancellationToken ct)
    {
        var telephony = options.Value;

        if (dn == telephony.ResolvedAppDn)
        {
            await HandleAppDnUpsertAsync(participantId, ct);
            return;
        }

        var routed = _routed.Values.FirstOrDefault(x => x.Extension == dn);
        if (routed is not null)
        {
            await RefreshRoutedAsync(routed, ct);
        }
    }

    public async Task OnParticipantRemovedAsync(string dn, int participantId, CancellationToken ct)
    {
        if (dn == options.Value.ResolvedAppDn)
        {
            EndIncoming(participantId);
        }

        var affected = _routed.Values
            .Where(x => x.Extension == dn || x.ParticipantIds.Contains(participantId))
            .ToArray();

        foreach (var routed in affected)
        {
            routed.ParticipantIds.Remove(participantId);
            await RefreshRoutedAsync(routed, ct);
        }
    }

    private async Task HandleAppDnUpsertAsync(int participantId, CancellationToken ct)
    {
        if (!options.Value.AutoRouteIncoming)
        {
            // The 3CX Call Script owns routing in this mode; see /api/callflow.
            return;
        }

        var now = DateTime.UtcNow;
        if (_lastLookup.TryGetValue(participantId, out var last)
            && (now - last).TotalMilliseconds < LookupThrottleMs)
        {
            return;
        }

        _lastLookup[participantId] = now;

        var participant = await TryGetParticipantAsync(options.Value.ResolvedAppDn, participantId, ct);
        if (participant is null)
        {
            return;
        }

        var configuredDid = options.Value.NormalizedDid;
        var did = RoutingResolver.Digits(participant.Did ?? string.Empty);
        if (configuredDid.Length > 0 && did != configuredDid)
        {
            return;
        }

        if (!IsRoutable(participant.Status))
        {
            EndIncoming(participantId);
            return;
        }

        if (_incoming.TryGetValue(participantId, out var existing))
        {
            existing.Status = participant.Status ?? existing.Status;
            existing.CallId = participant.CallId ?? existing.CallId;
            return;
        }

        var phone = participant.CallerId ?? string.Empty;
        var incoming = new IncomingState
        {
            ParticipantId = participantId,
            CallId = participant.CallId ?? 0,
            Phone = phone,
            CallerName = string.IsNullOrWhiteSpace(participant.CallerName)
                ? (string.IsNullOrWhiteSpace(phone) ? "Sconosciuto" : phone)
                : participant.CallerName!,
            Did = did,
            Status = participant.Status ?? "Unknown",
            AtUtc = DateTime.UtcNow
        };
        _incoming[participantId] = incoming;

        if (RoutingResolver.Digits(phone).Length < 6)
        {
            await RecordAsync(null, null, incoming, RoutingOutcome.NoOperator, "NO_CALLER_ID", null, ct);
            await AlertAsync("NO_CALLER_ID", incoming, null, "Caller number is empty or invalid.", ct);
            return;
        }

        var resolution = await resolver.ResolveAsync(phone, ct);
        if (resolution.Case is null)
        {
            await RecordAsync(null, null, incoming, RoutingOutcome.NoOperator, "NO_CASE", null, ct);
            await AlertAsync("NO_CASE", incoming, null, "No open case matches the caller number.", ct);
            return;
        }

        if (resolution.Operator is null || string.IsNullOrWhiteSpace(resolution.Operator.Extension))
        {
            var fallback = options.Value.FallbackExtension?.Trim();
            if (!string.IsNullOrWhiteSpace(fallback))
            {
                try
                {
                    await RouteAsync(incoming, fallback, ct);
                    await RecordAsync(resolution.Case, null, incoming, RoutingOutcome.Fallback, resolution.Reason, null, ct);
                    await AlertAsync("FALLBACK", incoming, resolution.Case.Id,
                        $"No operator available; routed to fallback {fallback}.", ct);
                }
                catch (Exception ex)
                {
                    await RecordAsync(resolution.Case, null, incoming, RoutingOutcome.Failed, resolution.Reason, ex.Message, ct);
                    await AlertAsync("ROUTE_FAILED", incoming, resolution.Case.Id, ex.Message, ct);
                }
            }
            else
            {
                await RecordAsync(resolution.Case, null, incoming, RoutingOutcome.NoOperator, resolution.Reason, null, ct);
                await AlertAsync("NO_OPERATOR", incoming, resolution.Case.Id,
                    "The case has no active operator with a current extension.", ct);
            }

            return;
        }

        try
        {
            var result = await RouteAsync(incoming, resolution.Operator.Extension, ct);
            await RecordAsync(resolution.Case, resolution.Operator, incoming, RoutingOutcome.Routed, resolution.Reason, null, ct);
            var recordId = await CreateInboundRecordAsync(incoming, resolution, ct);

            var view = new IncomingCallView(
                incoming.ParticipantId,
                result?.CallId ?? incoming.CallId,
                incoming.Phone,
                incoming.CallerName,
                incoming.Did,
                incoming.Status,
                DateTime.UtcNow,
                resolution.Case.Id,
                resolution.Case.ExternalRef,
                resolution.Case.FirstName,
                resolution.Case.LastName,
                resolution.Case.TaxCode,
                resolution.Operator.Id,
                resolution.Operator.DisplayName,
                resolution.Operator.Extension,
                resolution.Reason);

            registry.Set(view);
            await realtime.SendToOperatorAsync(
                resolution.Operator.Id,
                new { type = "incoming-call", call = view },
                ct);

            _incoming.Remove(participantId);
            _lastLookup.Remove(participantId);

            var routed = new RoutedState
            {
                OperatorId = resolution.Operator.Id,
                Extension = resolution.Operator.Extension,
                CallId = result?.CallId ?? incoming.CallId,
                IncomingParticipantId = incoming.ParticipantId,
                CaseId = resolution.Case.Id,
                Phone = incoming.Phone,
                RecordId = recordId,
                StartedAtUtc = incoming.AtUtc
            };

            if (result?.ParticipantId is int routedParticipantId)
            {
                routed.ParticipantIds.Add(routedParticipantId);
            }

            _routed[routed.IncomingParticipantId] = routed;

            logger.LogInformation(
                "Incoming call from {Phone} routed to operator {OperatorId} on extension {Extension} ({Reason}).",
                incoming.Phone, resolution.Operator.Id, resolution.Operator.Extension, resolution.Reason);
        }
        catch (Exception ex)
        {
            await RecordAsync(resolution.Case, resolution.Operator, incoming, RoutingOutcome.Failed, resolution.Reason, ex.Message, ct);
            await AlertAsync("ROUTE_FAILED", incoming, resolution.Case.Id, ex.Message, ct);
            logger.LogError(ex, "Failed to route incoming call from {Phone}.", incoming.Phone);
        }
    }

    private async Task<RoutedResult?> RouteAsync(
        IncomingState incoming,
        string destination,
        CancellationToken ct)
    {
        var appDn = options.Value.ResolvedAppDn;
        var response = await gateway.RequestAsync(
            $"/callcontrol/{appDn}/participants/{incoming.ParticipantId}/routeto",
            new
            {
                destination,
                reason = "BasedOnDID",
                timeout = 60
            },
            ct);

        if (response is not { ValueKind: JsonValueKind.Object } document
            || !document.TryGetProperty("result", out var result)
            || result.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new RoutedResult(
            ReadInt(result, "id"),
            ReadLong(result, "callid"));
    }

    private async Task<ParticipantSnapshot?> TryGetParticipantAsync(
        string dn,
        int participantId,
        CancellationToken ct)
    {
        try
        {
            var response = await gateway.RequestAsync(
                $"/callcontrol/{dn}/participants/{participantId}",
                null,
                ct);

            if (response is not { ValueKind: JsonValueKind.Object } participant)
            {
                return null;
            }

            return new ParticipantSnapshot(
                ReadInt(participant, "id"),
                ReadLong(participant, "callid"),
                ReadString(participant, "status"),
                ReadString(participant, "party_did"),
                ReadString(participant, "party_caller_id"),
                ReadString(participant, "party_caller_name"),
                ReadString(participant, "dn"));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read 3CX participant {ParticipantId} on {Dn}.", participantId, dn);
            return null;
        }
    }

    private async Task RefreshRoutedAsync(RoutedState routed, CancellationToken ct)
    {
        try
        {
            var response = await gateway.RequestAsync(
                $"/callcontrol/{routed.Extension}/participants",
                null,
                ct);

            if (response is not { ValueKind: JsonValueKind.Array } participants)
            {
                return;
            }

            var ids = new HashSet<int>();
            string? status = null;
            string? internalStatus = null;

            foreach (var participant in participants.EnumerateArray())
            {
                if (ReadLong(participant, "callid") != routed.CallId)
                {
                    continue;
                }

                if (ReadInt(participant, "id") is int id)
                {
                    ids.Add(id);
                }

                var participantStatus = ReadString(participant, "status");
                status ??= participantStatus;
                if (ReadString(participant, "party_dn") is null)
                {
                    internalStatus ??= participantStatus;
                }
            }

            routed.ParticipantIds = ids;

            var effectiveStatus = internalStatus ?? status;
            if (!string.IsNullOrWhiteSpace(effectiveStatus)
                && !string.Equals(effectiveStatus, routed.LastStatus, StringComparison.OrdinalIgnoreCase))
            {
                routed.LastStatus = effectiveStatus;
                var lifecycle = MapLifecycle(effectiveStatus);
                if (lifecycle == CallLifecycle.Active && routed.AnsweredAtUtc is null)
                {
                    routed.AnsweredAtUtc = DateTime.UtcNow;
                }
                await UpdateInboundRecordAsync(routed, lifecycle, answeredAt: routed.AnsweredAtUtc, endedAt: null, ct);
                await realtime.SendToOperatorAsync(
                    routed.OperatorId,
                    new
                    {
                        type = "call-state",
                        participantId = routed.IncomingParticipantId,
                        callId = routed.CallId,
                        status = effectiveStatus
                    },
                    ct);
            }

            if (ids.Count == 0)
            {
                EndRouted(routed);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not refresh routed call on {Extension}.", routed.Extension);
        }
    }

    private void EndIncoming(int participantId)
    {
        var wasRouted = _routed.ContainsKey(participantId);

        _incoming.Remove(participantId);
        _lastLookup.Remove(participantId);

        // When the route point leg disappears because the call was routed, the
        // notification must stay until the routed call ends.
        if (!wasRouted)
        {
            registry.RemoveByParticipant(participantId);
        }
    }

    private void EndRouted(RoutedState routed)
    {
        _routed.Remove(routed.IncomingParticipantId);
        registry.RemoveByParticipant(routed.IncomingParticipantId);

        var endedAt = DateTime.UtcNow;
        var duration = routed.AnsweredAtUtc is null
            ? 0
            : (int)Math.Max(0, (endedAt - routed.AnsweredAtUtc.Value).TotalSeconds);

        _ = UpdateInboundRecordAsync(
            routed,
            CallLifecycle.Ended,
            answeredAt: routed.AnsweredAtUtc,
            endedAt: endedAt,
            CancellationToken.None);

        _ = realtime.SendToOperatorAsync(
            routed.OperatorId,
            new
            {
                type = "call-ended",
                participantId = routed.IncomingParticipantId,
                recordId = routed.RecordId,
                callId = routed.CallId,
                caseId = routed.CaseId,
                durationSeconds = duration,
                direction = nameof(CallDirection.Inbound)
            },
            CancellationToken.None);

        logger.LogInformation(
            "Routed call {CallId} from {Phone} ended (operator {OperatorId}).",
            routed.CallId, routed.Phone, routed.OperatorId);
    }

    private async Task<long?> CreateInboundRecordAsync(
        IncomingState incoming,
        RoutingResolution resolution,
        CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
            var record = new CallRecord
            {
                CaseId = resolution.Case?.Id,
                InsuranceId = resolution.Case?.InsuranceId,
                OperatorId = resolution.Operator?.Id,
                Direction = CallDirection.Inbound,
                Status = CallLifecycle.Ringing,
                Phone = incoming.Phone,
                Extension = resolution.Operator?.Extension ?? string.Empty,
                StartedAtUtc = incoming.AtUtc,
                ThreeCxCallId = incoming.CallId == 0 ? null : incoming.CallId,
                ThreeCxParticipantId = incoming.ParticipantId,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            db.CallRecords.Add(record);
            await db.SaveChangesAsync(ct);
            return record.Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not create the inbound call record.");
            return null;
        }
    }

    private async Task UpdateInboundRecordAsync(
        RoutedState routed,
        CallLifecycle status,
        DateTime? answeredAt,
        DateTime? endedAt,
        CancellationToken ct)
    {
        if (routed.RecordId is not long recordId)
        {
            return;
        }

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
                record.DurationSeconds = record.AnsweredAtUtc is null
                    ? 0
                    : (int)Math.Max(0, (endedAt.Value - record.AnsweredAtUtc.Value).TotalSeconds);
            }
            record.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not update the inbound call record.");
        }
    }

    private static CallLifecycle MapLifecycle(string? status) =>
        status?.ToLowerInvariant() switch
        {
            "connected" or "answered" or "talking" or "established" => CallLifecycle.Active,
            "hold" or "held" => CallLifecycle.Held,
            "ringing" => CallLifecycle.Ringing,
            _ => CallLifecycle.Dialing
        };

    private async Task RecordAsync(
        RoutingCase? caseRow,
        RoutingOperator? operatorTarget,
        IncomingState incoming,
        RoutingOutcome outcome,
        string reason,
        string? error,
        CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
            db.RoutingDecisions.Add(new RoutingDecision
            {
                CaseId = caseRow?.Id,
                InsuranceId = caseRow?.InsuranceId,
                OperatorId = operatorTarget?.Id,
                Extension = operatorTarget?.Extension,
                CallerPhone = incoming.Phone,
                Did = incoming.Did,
                Reason = reason,
                Outcome = outcome,
                ParticipantId = incoming.ParticipantId,
                CallId = incoming.CallId == 0 ? null : incoming.CallId,
                Error = error is { Length: > 500 } ? error[..500] : error,
                CreatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not persist the routing decision.");
        }
    }

    private Task AlertAsync(
        string reason,
        IncomingState incoming,
        int? caseId,
        string detail,
        CancellationToken ct) =>
        realtime.BroadcastAsync(
            new
            {
                type = "routing-alert",
                reason,
                phone = incoming.Phone,
                caseId,
                detail,
                atUtc = DateTime.UtcNow
            },
            ct);

    private static bool IsRoutable(string? status) =>
        status is not null
        && (status.Equals("Ringing", StringComparison.OrdinalIgnoreCase)
            || status.Equals("Connected", StringComparison.OrdinalIgnoreCase)
            || status.Equals("Hold", StringComparison.OrdinalIgnoreCase)
            || status.Equals("Held", StringComparison.OrdinalIgnoreCase));

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number)
            ? number
            : null;

    private static long? ReadLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;

    private sealed class IncomingState
    {
        public required int ParticipantId { get; init; }
        public long CallId { get; set; }
        public required string Phone { get; init; }
        public required string CallerName { get; init; }
        public required string Did { get; init; }
        public required string Status { get; set; }
        public required DateTime AtUtc { get; init; }
    }

    private sealed class RoutedState
    {
        public required int OperatorId { get; init; }
        public required string Extension { get; init; }
        public required long CallId { get; init; }
        public required int IncomingParticipantId { get; init; }
        public required int? CaseId { get; init; }
        public required string Phone { get; init; }
        public HashSet<int> ParticipantIds { get; set; } = [];
        public string? LastStatus { get; set; }
        public long? RecordId { get; init; }
        public required DateTime StartedAtUtc { get; init; }
        public DateTime? AnsweredAtUtc { get; set; }
    }

    private sealed record ParticipantSnapshot(
        int? Id,
        long? CallId,
        string? Status,
        string? Did,
        string? CallerId,
        string? CallerName,
        string? Dn);

    private sealed record RoutedResult(int? ParticipantId, long? CallId);
}
