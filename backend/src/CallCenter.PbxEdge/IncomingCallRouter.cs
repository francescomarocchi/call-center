using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CallCenter.PbxEdge;

/// <summary>
/// Turns an incoming Call Control participant into a routing decision:
/// caller phone -> open case -> case owner (or pool) -> current extension,
/// then executes `routeto` and notifies the operator over /ws.
/// </summary>
public sealed class IncomingCallRouter(
    IPbxCallStore store,
    ITelephonyGateway gateway,
    IRealtimePublisher realtime,
    IncomingCallRegistry registry,
    CallWaitingRegistry callWaiting,
    InboundCallTracker inboundTracker,
    OperatorWorkState workState,
    IPbxRuntimeSettings runtime,
    IPbxRoutingResolver resolver,
    IOptions<TelephonyOptions> options,
    ILogger<IncomingCallRouter> logger)
{
    private const int LookupThrottleMs = 1_000;

    private readonly Dictionary<int, IncomingState> _incoming = new();
    private readonly Dictionary<int, RoutedState> _routed = new();
    private readonly Dictionary<string, QueueCallState> _queueCalls = new();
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
            return;
        }

        await HandleOperatorExtensionUpsertAsync(dn, participantId, ct);
    }

    public async Task OnParticipantRemovedAsync(string dn, int participantId, CancellationToken ct)
    {
        if (dn == options.Value.ResolvedAppDn)
        {
            await EndIncomingAsync(participantId, ct);
        }

        _queueCalls.Remove(QueueKey(dn, participantId));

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
            // The PBX queue/script owns routing and uses POST /api/prompts.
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
        var did = PhoneNumbers.Digits(participant.Did ?? string.Empty);
        if (configuredDid.Length > 0 && did != configuredDid)
        {
            return;
        }

        if (!IsRoutable(participant.Status))
        {
            await EndIncomingAsync(participantId, ct);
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

        if (PhoneNumbers.Digits(phone).Length < 6)
        {
            await AlertAsync("NO_CALLER_ID", incoming, null, "Caller number is empty or invalid.", ct);
            return;
        }

        var resolution = await resolver.ResolveAsync(
            phone,
            ct,
            allowUnassignedCases: true);
        if (resolution.Case is null)
        {
            await AlertAsync("NO_CASE", incoming, null, "No open case matches the caller number.", ct);
            return;
        }

        if (resolution.Operator is null || string.IsNullOrWhiteSpace(resolution.Operator.Extension))
        {
            await HandleUnavailableOperatorAsync(resolution.Case, incoming, ct);
            return;
        }

        try
        {
            var result = await RouteAsync(incoming, resolution.Operator.Extension, ct);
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
                resolution.Reason,
                InteractionId: null,
                RecordId: recordId);

            await registry.SetAsync(view, ct);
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
            await AlertAsync("ROUTE_FAILED", incoming, resolution.Case.Id, ex.Message, ct);
            logger.LogError(ex, "Failed to route incoming call from {Phone}.", incoming.Phone);
        }
    }

    private async Task HandleUnavailableOperatorAsync(
        RoutingCase caseRow,
        IncomingState incoming,
        CancellationToken ct)
    {
        var fallback = options.Value.FallbackExtension?.Trim();
        if (string.IsNullOrWhiteSpace(fallback))
        {
            await AlertAsync("NO_OPERATOR", incoming, caseRow.Id,
                "The case has no active operator with a current extension.", ct);
            return;
        }

        try
        {
            await RouteAsync(incoming, fallback, ct);
            await AlertAsync("FALLBACK", incoming, caseRow.Id,
                $"No operator available; routed to fallback {fallback}.", ct);
        }
        catch (Exception ex)
        {
            await AlertAsync("ROUTE_FAILED", incoming, caseRow.Id, ex.Message, ct);
        }
    }

    /// <summary>
    /// A call delivered by a 3CX queue does not pass through /api/prompts.
    /// When the PBX API client is configured to monitor the operator
    /// extensions, the participant event is our first live view of that call.
    /// </summary>
    private async Task HandleOperatorExtensionUpsertAsync(
        string dn,
        int participantId,
        CancellationToken ct)
    {
        var key = QueueKey(dn, participantId);
        if (_queueCalls.ContainsKey(key))
        {
            return;
        }

        var operatorTarget = await store.FindOperatorByExtensionAsync(dn, ct);
        if (operatorTarget is null)
        {
            return;
        }

        var participant = await TryGetParticipantAsync(dn, participantId, ct);
        if (participant is null || !LooksLikeQueueInbound(participant, dn))
        {
            return;
        }

        var caller = participant.CallerId!.Trim();
        var notice = await callWaiting.FindByPhoneAsync(caller, ct);
        if (notice is null && string.IsNullOrWhiteSpace(participant.Did))
        {
            return;
        }

        if (await store.HasTrackedCallAsync(
            operatorTarget.Id,
            caller,
            participant.CallId,
            participant.Id,
            notice is not null,
            ct))
        {
            return;
        }

        var caseDetails = notice is null
            ? await store.FindSingleCaseAsync(caller, operatorTarget.InsuranceId, ct)
            : null;

        var caseId = notice?.CaseId ?? caseDetails?.Id;
        var firstName = notice?.FirstName ?? caseDetails?.FirstName;
        var lastName = notice?.LastName ?? caseDetails?.LastName;
        var externalRef = notice?.ExternalRef ?? caseDetails?.ExternalRef;
        var taxCode = notice?.TaxCode ?? caseDetails?.TaxCode;
        var callerName = notice?.CallerName ?? participant.CallerName;
        if (string.IsNullOrWhiteSpace(callerName))
        {
            callerName = $"{firstName} {lastName}".Trim();
        }
        if (string.IsNullOrWhiteSpace(callerName))
        {
            callerName = caller;
        }

        var interactionId = Guid.NewGuid();
        var record = await CreateOrReuseQueueRecordAsync(
            operatorTarget,
            dn,
            caller,
            participant,
            caseId,
            notice?.HistoryId,
            ct);
        if (record is null)
        {
            return;
        }

        var view = new IncomingCallView(
            ParticipantId: participant.Id ?? participantId,
            CallId: participant.CallId ?? 0,
            Phone: caller,
            CallerName: callerName!,
            Did: participant.Did ?? string.Empty,
            Status: MapLifecycle(participant.Status).ToString(),
            AtUtc: DateTime.UtcNow,
            CaseId: record.CaseId,
            ExternalRef: externalRef,
            FirstName: firstName,
            LastName: lastName,
            TaxCode: taxCode,
            OperatorId: operatorTarget.Id,
            OperatorName: operatorTarget.DisplayName,
            Extension: dn,
            Reason: "QUEUE_CALL",
            InteractionId: interactionId,
            RecordId: record.Id);

        _queueCalls[key] = new QueueCallState(participant.Id ?? participantId, interactionId);

        // The orange "while busy" notice becomes the blue live-call banner
        // when the queue delivers the call to the same operator.
        var removed = await callWaiting.RemoveByPhoneAsync(operatorTarget.Id, caller, ct);
        if (removed is not null)
        {
            await realtime.SendToOperatorAsync(
                operatorTarget.Id,
                new { type = "call-waiting-closed", id = removed.Id },
                ct);
        }

        await registry.SetAsync(view, ct);
        await realtime.SendToOperatorAsync(
            operatorTarget.Id,
            new { type = "incoming-call", call = view },
            ct);

        inboundTracker.Start(
            interactionId,
            record.Id,
            operatorTarget.Id,
            dn,
            caller,
            record.CaseId);

        logger.LogInformation(
            "Queue call from {Phone} delivered to operator {OperatorId} on {Extension} (record {RecordId}).",
            caller,
            operatorTarget.Id,
            dn,
            record.Id);
    }

    private async Task<PbxCallRecordRef?> CreateOrReuseQueueRecordAsync(
        PbxOperatorTarget operatorTarget,
        string extension,
        string phone,
        ParticipantSnapshot participant,
        int? caseId,
        string? historyId,
        CancellationToken ct)
    {
        try
        {
            return await store.CreateOrReuseQueueRecordAsync(
                new PbxQueueRecordDraft(
                    caseId,
                    operatorTarget.InsuranceId,
                    operatorTarget.Id,
                    phone,
                    extension,
                    participant.CallId,
                    participant.Id,
                    historyId),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not create the queue call record for {Phone}.", phone);
            return null;
        }
    }

    private static bool LooksLikeQueueInbound(
        ParticipantSnapshot participant,
        string extension)
    {
        if (!IsRoutable(participant.Status))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(participant.CallerId))
        {
            return false;
        }

        // 3CX uses this sentinel as the caller id while setting up an outbound
        // makecall; it is not an inbound caller.
        if (string.Equals(
            participant.CallerId.Trim(),
            "MakeCall",
            StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (SameDn(participant.CallerId, extension))
        {
            return false;
        }

        if (SameDn(participant.OriginatedByDn, extension))
        {
            return false;
        }

        return true;
    }

    private static bool SameDn(string? value, string expected)
    {
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        if (string.Equals(value.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var valueDigits = PhoneNumbers.Digits(value);
        var expectedDigits = PhoneNumbers.Digits(expected);
        return valueDigits.Length > 0 && valueDigits == expectedDigits;
    }

    private static string QueueKey(string dn, int participantId) => $"{dn}:{participantId}";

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
                ReadString(participant, "dn"),
                ReadString(participant, "originated_by_dn"),
                ReadString(participant, "party_dn"),
                ReadString(participant, "party_dn_type"));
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
                        status = effectiveStatus,
                        rawStatus = effectiveStatus
                    },
                    ct);
            }

            if (ids.Count == 0)
            {
                await EndRoutedAsync(routed, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not refresh routed call on {Extension}.", routed.Extension);
        }
    }

    private async Task EndIncomingAsync(int participantId, CancellationToken ct)
    {
        var wasRouted = _routed.ContainsKey(participantId);

        _incoming.Remove(participantId);
        _lastLookup.Remove(participantId);

        // When the route point leg disappears because the call was routed, the
        // notification must stay until the routed call ends.
        if (!wasRouted)
        {
            await registry.RemoveByParticipantAsync(participantId, ct);
        }
    }

    private async Task EndRoutedAsync(RoutedState routed, CancellationToken ct)
    {
        _routed.Remove(routed.IncomingParticipantId);
        await registry.RemoveByParticipantAsync(routed.IncomingParticipantId, ct);

        var endedAt = DateTime.UtcNow;
        var duration = routed.AnsweredAtUtc is null
            ? 0
            : (int)Math.Max(0, (endedAt - routed.AnsweredAtUtc.Value).TotalSeconds);

        var wrapUpSeconds = await runtime.GetWrapUpSecondsAsync(CancellationToken.None);
        await workState.BeginWrapUpAsync(
            routed.OperatorId,
            TimeSpan.FromSeconds(wrapUpSeconds),
            CancellationToken.None);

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
            return await store.CreateInboundRecordAsync(
                new PbxInboundRecordDraft(
                    resolution.Case?.Id,
                    resolution.Case?.InsuranceId,
                    resolution.Operator?.Id,
                    resolution.Operator?.Extension ?? string.Empty,
                    incoming.Phone,
                    incoming.CallId == 0 ? null : incoming.CallId,
                    incoming.ParticipantId,
                    incoming.AtUtc),
                ct);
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
            await store.UpdateCallRecordAsync(
                recordId,
                new CallRecordUpdate(status, answeredAt, endedAt),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not update the inbound call record.");
        }
    }

    internal static CallLifecycle MapLifecycle(string? status) =>
        status?.ToLowerInvariant() switch
        {
            "connected" or "answered" or "talking" or "established" => CallLifecycle.Active,
            "hold" or "held" => CallLifecycle.Held,
            "ringing" => CallLifecycle.Ringing,
            _ => CallLifecycle.Dialing
        };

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

    internal static bool IsRoutable(string? status) =>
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
        string? Dn,
        string? OriginatedByDn,
        string? PartyDn,
        string? PartyDnType);

    private sealed record RoutedResult(int? ParticipantId, long? CallId);

    private sealed record QueueCallState(int ParticipantId, Guid InteractionId);
}
