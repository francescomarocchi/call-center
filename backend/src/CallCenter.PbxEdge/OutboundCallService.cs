using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CallCenter.PbxEdge;

public sealed record OutboundCallRequest(
    int OperatorId,
    string Extension,
    int CaseId,
    int InsuranceId,
    string Phone,
    string? ExternalRef,
    string? FirstName,
    string? LastName);

public sealed record OutboundCallStartResult(
    long RecordId,
    string Phone,
    string Extension,
    CallLifecycle Status,
    DateTime StartedAtUtc);

/// <summary>
/// Places an outbound call from the operator's current extension and tracks it
/// to completion through the shared ActiveCalls snapshot (the call socket is the
/// fallback when that snapshot is stale) while persisting the record and pushing
/// state to the operator.
/// </summary>
public sealed class OutboundCallService(
    IPbxCallStore store,
    ThreeCxTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    ActiveCallsMonitor activeCalls,
    IRealtimePublisher realtime,
    OperatorWorkState workState,
    IPbxRuntimeSettings runtime,
    IOptions<TelephonyOptions> options,
    ILogger<OutboundCallService> logger) : IOutboundCallService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private const int MakeCallTimeoutSeconds = 60;
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(30);

    public async Task<OutboundCallStartResult> StartAsync(
        OutboundCallRequest request,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var recordId = await store.CreateOutboundRecordAsync(
            new PbxOutboundRecordDraft(
                request.CaseId,
                request.InsuranceId,
                request.OperatorId,
                request.Phone,
                request.Extension,
                now),
            ct);

        CallControlConnection connection;
        try
        {
            connection = await CallControlConnection.OpenAsync(tokens, options.Value, ct, forceRefresh: false);
        }
        catch (Exception first)
        {
            try
            {
                connection = await CallControlConnection.OpenAsync(tokens, options.Value, ct, forceRefresh: true);
            }
            catch (Exception second)
            {
                await UpdateAsync(recordId, CallLifecycle.Failed, null, DateTime.UtcNow, 0, null, ErrorText(second), ct);
                throw new ThreeCxException($"Could not open a 3CX call socket: {ErrorText(second)}", null, first);
            }
        }

        var attempts = new List<OutboundDevice?>();
        var acceptedAttempt = -1;

        try
        {
            // 3CX's legacy "/callcontrol/{dn}/makecall" can return
            // "call transfer failed" after ringing the operator. The
            // device-specific endpoint is the reliable form, and doing it
            // over HTTP lets us inspect 3CX's actual response.
            var devices = await ResolveOutboundDevicesAsync(request.Extension, recordId, ct);
            if (devices.Count > 0)
            {
                attempts.AddRange(devices.Select(device => (OutboundDevice?)device));
            }
            else
            {
                // Preserve the legacy DN fallback when 3CX returns no device list.
                attempts.Add(null);
            }

            Exception? lastMakeCallError = null;
            for (var attempt = 0; attempt < attempts.Count; attempt++)
            {
                lastMakeCallError = await TrySendMakeCallAsync(
                    request.Extension,
                    attempts[attempt],
                    request.Phone,
                    recordId,
                    attempt + 1,
                    attempts.Count,
                    ct);
                if (lastMakeCallError is null)
                {
                    acceptedAttempt = attempt;
                    break;
                }
            }

            if (acceptedAttempt < 0)
            {
                throw lastMakeCallError
                    ?? new ThreeCxException("No registered device accepted the outbound call.");
            }
        }
        catch (Exception ex)
        {
            await UpdateAsync(recordId, CallLifecycle.Failed, null, DateTime.UtcNow, 0, null, ErrorText(ex), ct);
            await connection.DisposeAsync();
            throw new ThreeCxException($"3CX rejected the outbound call: {ErrorText(ex)}");
        }

        await realtime.SendToOperatorAsync(
            request.OperatorId,
            new
            {
                type = "outbound-call",
                call = new
                {
                    recordId,
                    caseId = request.CaseId,
                    externalRef = request.ExternalRef,
                    firstName = request.FirstName,
                    lastName = request.LastName,
                    phone = request.Phone,
                    extension = request.Extension,
                    status = CallLifecycle.Dialing.ToString(),
                    startedAtUtc = now
                }
            },
            ct);

        _ = Task.Run(
            () => TrackAsync(
                connection,
                recordId,
                request.OperatorId,
                request.Extension,
                request.Phone,
                attempts,
                acceptedAttempt,
                CancellationToken.None),
            CancellationToken.None);
        return new OutboundCallStartResult(
            recordId,
            request.Phone,
            request.Extension,
            CallLifecycle.Dialing,
            now);
    }

    private async Task TrackAsync(
        CallControlConnection connection,
        long recordId,
        int operatorId,
        string extension,
        string phone,
        IReadOnlyList<OutboundDevice?> attempts,
        int acceptedAttempt,
        CancellationToken appStopping)
    {
        using var lease = activeCalls.Subscribe();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(appStopping);
        timeout.CancelAfter(MaxDuration);

        var runTask = connection.RunAsync(_ => ValueTask.CompletedTask, timeout.Token);
        var fallbackGrace = options.Value.OutboundDeviceFallbackGrace;
        var seenLegs = false;
        var answeredAt = (DateTime?)null;
        var lastStatus = CallLifecycle.Dialing;
        var attemptIndex = acceptedAttempt;
        var attemptStartedAt = DateTime.UtcNow;
        long? callId = null;
        var failed = false;
        var failureReason = "Call did not connect.";

        async Task<bool> TryFallbackAsync()
        {
            logger.LogWarning(
                "Outbound {RecordId}: no call leg appeared for device attempt {Attempt}/{Total} via {Device} within {GraceMs} ms (device likely declined or unreachable).",
                recordId,
                attemptIndex + 1,
                attempts.Count,
                DescribeDevice(attempts[attemptIndex]),
                (int)fallbackGrace.TotalMilliseconds);

            var nextAttempt = await TryNextDeviceAsync(
                extension,
                phone,
                recordId,
                attempts,
                attemptIndex,
                timeout.Token);
            if (nextAttempt >= attempts.Count)
            {
                logger.LogWarning(
                    "Outbound {RecordId}: all {Total} device attempt(s) exhausted with no call leg; failing call.",
                    recordId,
                    attempts.Count);
                failureReason = "No call leg appeared after trying all registered devices.";
                return false;
            }

            attemptIndex = nextAttempt;
            attemptStartedAt = DateTime.UtcNow;
            return true;
        }

        try
        {
            while (!timeout.IsCancellationRequested && connection.IsOpen)
            {
                await Task.Delay(PollInterval, timeout.Token);

                // XAPI ActiveCalls is the reliable source for calls on user
                // extensions; the Call Control participant endpoint only sees
                // the application DN on this PBX.
                if (activeCalls.TryGetFresh(out var active))
                {
                    var activeMatch = ActiveCallsService.Find(
                        active,
                        extension,
                        phone,
                        allowPhoneOnly: true);
                    if (activeMatch is null)
                    {
                        if (seenLegs)
                        {
                            break;
                        }

                        if (!ShouldFallbackToNextDevice(
                                seenLegs,
                                attemptStartedAt,
                                DateTime.UtcNow,
                                fallbackGrace))
                        {
                            continue;
                        }

                        if (!await TryFallbackAsync())
                        {
                            failed = true;
                            break;
                        }

                        continue;
                    }

                    if (!seenLegs)
                    {
                        seenLegs = true;
                        logger.LogInformation(
                            "Outbound {RecordId}: call leg detected on device attempt {Attempt}/{Total} via {Device} (status {RawStatus}); stopping device fallback.",
                            recordId,
                            attemptIndex + 1,
                            attempts.Count,
                            DescribeDevice(attempts[attemptIndex]),
                            activeMatch.Status ?? "?");
                    }

                    callId ??= activeMatch.Id;

                    var activeStatus = MapActiveStatus(activeMatch.Status);
                    if (activeStatus == CallLifecycle.Active && answeredAt is null)
                    {
                        answeredAt = activeMatch.EstablishedAt ?? DateTime.UtcNow;
                    }

                    if (activeStatus != lastStatus)
                    {
                        logger.LogInformation(
                            "Outbound {RecordId}: XAPI {RawStatus} -> {Status}.",
                            recordId,
                            activeMatch.Status,
                            activeStatus);
                        lastStatus = activeStatus;
                        await UpdateAsync(
                            recordId,
                            activeStatus,
                            answeredAt,
                            null,
                            null,
                            callId,
                            null,
                            timeout.Token);
                        await realtime.SendToOperatorAsync(
                            operatorId,
                            new
                            {
                                type = "call-state",
                                recordId,
                                callId,
                                status = activeStatus.ToString(),
                                rawStatus = activeMatch.Status
                            },
                            timeout.Token);
                    }

                    continue;
                }

                JsonElement? response;
                try
                {
                    response = await connection.RequestAsync("/callcontrol", null, timeout.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Outbound poll failed for record {RecordId}.", recordId);
                    break;
                }

                var participants = ExtractParticipants(response, extension);
                if (participants.Count == 0)
                {
                    if (seenLegs)
                    {
                        break;
                    }

                    if (!ShouldFallbackToNextDevice(
                            seenLegs,
                            attemptStartedAt,
                            DateTime.UtcNow,
                            fallbackGrace))
                    {
                        continue;
                    }

                    if (!await TryFallbackAsync())
                    {
                        failed = true;
                        break;
                    }

                    continue;
                }

                if (!seenLegs)
                {
                    seenLegs = true;
                    logger.LogInformation(
                        "Outbound {RecordId}: call leg detected on device attempt {Attempt}/{Total} via {Device} (Call Control); stopping device fallback.",
                        recordId,
                        attemptIndex + 1,
                        attempts.Count,
                        DescribeDevice(attempts[attemptIndex]));
                }

                callId ??= participants.Select(x => x.CallId).FirstOrDefault(x => x.HasValue);

                var status = MapStatus(participants);
                if (status == CallLifecycle.Active && answeredAt is null)
                {
                    answeredAt = DateTime.UtcNow;
                }

                if (status != lastStatus)
                {
                    lastStatus = status;
                    await UpdateAsync(recordId, status, answeredAt, null, null, callId, null, timeout.Token);
                    await realtime.SendToOperatorAsync(
                        operatorId,
                        new
                        {
                            type = "call-state",
                            recordId,
                            callId,
                            status = status.ToString(),
                            rawStatus = participants
                                .Select(x => x.Status)
                                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
                        },
                        timeout.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Call ended by timeout or shutdown.
        }
        catch (Exception ex)
        {
            failed = true;
            logger.LogWarning(ex, "Outbound tracking failed for record {RecordId}.", recordId);
        }
        finally
        {
            var endedAt = DateTime.UtcNow;
            var finalStatus = failed ? CallLifecycle.Failed : CallLifecycle.Ended;
            var duration = answeredAt is null
                ? 0
                : (int)Math.Max(0, (endedAt - answeredAt.Value).TotalSeconds);

            await UpdateAsync(
                recordId,
                finalStatus,
                answeredAt,
                endedAt,
                duration,
                callId,
                failed ? failureReason : null,
                CancellationToken.None);

            await realtime.SendToOperatorAsync(
                operatorId,
                new
                {
                    type = "call-ended",
                    recordId,
                    callId,
                    durationSeconds = duration,
                    direction = nameof(CallDirection.Outbound)
                },
                CancellationToken.None);

            if (!failed && !appStopping.IsCancellationRequested)
            {
                var wrapUpSeconds = await runtime.GetWrapUpSecondsAsync(CancellationToken.None);
                await workState.BeginWrapUpAsync(
                    operatorId,
                    TimeSpan.FromSeconds(wrapUpSeconds),
                    CancellationToken.None);
            }

            try
            {
                timeout.Cancel();
                await runTask;
            }
            catch
            {
                // Socket teardown is best effort.
            }

            await connection.DisposeAsync();
        }
    }

    private async Task<List<OutboundDevice>> ResolveOutboundDevicesAsync(
        string extension,
        long recordId,
        CancellationToken ct)
    {
        try
        {
            var token = await tokens.GetAsync(forceRefresh: false, ct);
            using var client = httpClientFactory.CreateClient("threecx");
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://{options.Value.NormalizedHost}/callcontrol/{Uri.EscapeDataString(extension)}/devices");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await client.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Outbound {RecordId}: device list for {Extension} returned {Status}: {Body}",
                    recordId,
                    extension,
                    (int)response.StatusCode,
                    body.Length > 300 ? body[..300] : body);
                return [];
            }

            using var document = JsonDocument.Parse(body);
            var devices = ParseOutboundDevices(document.RootElement);
            var preferred = options.Value.OutboundDevice;
            var ordered = OrderOutboundDevices(devices, preferred);

            logger.LogInformation(
                "Outbound {RecordId}: {Count} device(s) on {Extension} in priority order: {Devices}",
                recordId,
                ordered.Count,
                extension,
                string.Join("; ", ordered.Select(DescribeDevice)));

            if (!string.IsNullOrWhiteSpace(preferred)
                && !ordered.Any(device => MatchesDevice(device, preferred.Trim())))
            {
                logger.LogWarning(
                    "Outbound {RecordId}: configured OutboundDevice preference '{Preference}' matched no registered device; using default priority order.",
                    recordId,
                    preferred);
            }

            return ordered;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Outbound {RecordId}: could not read devices for {Extension}.",
                recordId,
                extension);
            return [];
        }
    }

    internal static List<OutboundDevice> ParseOutboundDevices(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("value", out var value))
        {
            root = value;
        }

        var devices = new List<OutboundDevice>();
        if (root.ValueKind != JsonValueKind.Array)
        {
            return devices;
        }

        foreach (var device in root.EnumerateArray())
        {
            if (device.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (device.TryGetProperty("device_id", out var idElement)
                && idElement.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(idElement.GetString()))
            {
                devices.Add(new OutboundDevice(
                    idElement.GetString()!,
                    ReadString(device, "user_agent")));
            }
        }

        return devices;
    }

    internal static List<OutboundDevice> OrderOutboundDevices(
        IReadOnlyList<OutboundDevice> devices,
        string? preferredSubstring)
    {
        if (devices.Count == 0)
        {
            return [];
        }

        var preference = preferredSubstring?.Trim();
        if (!string.IsNullOrWhiteSpace(preference))
        {
            var preferred = devices
                .Where(device => MatchesDevice(device, preference))
                .ToList();
            if (preferred.Count > 0)
            {
                var rest = devices
                    .Where(device => !preferred.Contains(device))
                    .OrderByDescending(IsDesktopDevice)
                    .ToList();
                return preferred.Concat(rest).ToList();
            }
        }

        return devices.OrderByDescending(IsDesktopDevice).ToList();
    }

    private static bool MatchesDevice(OutboundDevice device, string preference) =>
        device.Id.Contains(preference, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrWhiteSpace(device.UserAgent)
            && device.UserAgent.Contains(preference, StringComparison.OrdinalIgnoreCase));

    private static bool IsDesktopDevice(OutboundDevice device)
    {
        var userAgent = device.UserAgent;
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return false;
        }

        if (userAgent.Contains("Mobile", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("iPhone", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("Android", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("iOS", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return userAgent.Contains("Windows", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("Desktop", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("Web", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("Chrome", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("Firefox", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("Edge", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("3CXPhone", StringComparison.OrdinalIgnoreCase);
    }

    private static string DescribeDevice(OutboundDevice? device) =>
        device is null
            ? "legacy DN"
            : $"{device.Id} ({device.UserAgent ?? "unknown"})";

    private async Task<Exception?> TrySendMakeCallAsync(
        string extension,
        OutboundDevice? device,
        string destination,
        long recordId,
        int attemptNumber,
        int totalAttempts,
        CancellationToken ct)
    {
        try
        {
            await SendMakeCallAsync(
                extension,
                device,
                destination,
                recordId,
                MakeCallTimeoutSeconds,
                attemptNumber,
                totalAttempts,
                ct);
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Outbound {RecordId}: makecall attempt {Attempt}/{Total} via {Device} was rejected: {Error}.",
                recordId,
                attemptNumber,
                totalAttempts,
                DescribeDevice(device),
                ErrorText(ex));
            return ex;
        }
    }

    private async Task<int> TryNextDeviceAsync(
        string extension,
        string phone,
        long recordId,
        IReadOnlyList<OutboundDevice?> attempts,
        int currentAttemptIndex,
        CancellationToken ct)
    {
        for (var next = currentAttemptIndex + 1; next < attempts.Count; next++)
        {
            logger.LogInformation(
                "Outbound {RecordId}: trying next registered device attempt {Attempt}/{Total} via {Device}.",
                recordId,
                next + 1,
                attempts.Count,
                DescribeDevice(attempts[next]));

            var error = await TrySendMakeCallAsync(
                extension,
                attempts[next],
                phone,
                recordId,
                next + 1,
                attempts.Count,
                ct);
            if (error is null)
            {
                return next;
            }
        }

        return attempts.Count;
    }

    private async Task SendMakeCallAsync(
        string extension,
        OutboundDevice? device,
        string destination,
        long recordId,
        int timeoutSeconds,
        int attemptNumber,
        int totalAttempts,
        CancellationToken ct)
    {
        var token = await tokens.GetAsync(forceRefresh: false, ct);
        using var client = httpClientFactory.CreateClient("threecx");

        var deviceId = device?.Id;
        var path = deviceId is null
            ? $"https://{options.Value.NormalizedHost}/callcontrol/{Uri.EscapeDataString(extension)}/makecall"
            : $"https://{options.Value.NormalizedHost}/callcontrol/{Uri.EscapeDataString(extension)}/devices/{Uri.EscapeDataString(deviceId)}/makecall";

        object payload = deviceId is null
            ? new { destination, timeout = timeoutSeconds }
            : new { destination, timeoutSec = timeoutSeconds };

        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new ThreeCxException(
                $"3CX makecall returned HTTP {(int)response.StatusCode}: {body}",
                (int)response.StatusCode,
                body);
        }

        logger.LogInformation(
            "Outbound {RecordId}: makecall attempt {Attempt}/{Total} accepted from {Extension} via {Device} to {Phone} ({Status}): {Body}",
            recordId,
            attemptNumber,
            totalAttempts,
            extension,
            DescribeDevice(device),
            destination,
            (int)response.StatusCode,
            body.Length > 300 ? body[..300] : body);
    }

    private async Task UpdateAsync(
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
            await store.UpdateCallRecordAsync(
                recordId,
                new CallRecordUpdate(status, answeredAt, endedAt, duration, callId, error),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not update call record {RecordId}.", recordId);
        }
    }

    internal static List<OutboundParticipant> ExtractParticipants(JsonElement? response, string extension)
    {
        var result = new List<OutboundParticipant>();
        if (response is not { ValueKind: JsonValueKind.Array } entries)
        {
            return result;
        }

        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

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
                if (participant.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                result.Add(new OutboundParticipant(
                    ReadInt(participant, "id"),
                    ReadLong(participant, "callid"),
                    ReadString(participant, "status")));
            }
        }

        return result;
    }

    internal static bool ShouldFallbackToNextDevice(
        bool seenLegs,
        DateTime attemptStartedAt,
        DateTime now,
        TimeSpan fallbackGrace) =>
        !seenLegs && now - attemptStartedAt > fallbackGrace;

    internal static CallLifecycle MapActiveStatus(string? status) =>
        status?.ToLowerInvariant() switch
        {
            "connected" or "answered" or "talking" or "established" or "active"
                => CallLifecycle.Active,
            "hold" or "held" => CallLifecycle.Held,
            "ringing" => CallLifecycle.Ringing,
            _ => CallLifecycle.Dialing
        };

    internal static CallLifecycle MapStatus(IReadOnlyList<OutboundParticipant> participants)
    {
        var statuses = participants.Select(x => x.Status ?? string.Empty).ToArray();

        if (statuses.Any(s => s.Equals("Connected", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Answered", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Talking", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Established", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Active", StringComparison.OrdinalIgnoreCase)))
        {
            return CallLifecycle.Active;
        }

        if (statuses.Any(s => s.Equals("Hold", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Held", StringComparison.OrdinalIgnoreCase)))
        {
            return CallLifecycle.Held;
        }

        if (statuses.Any(s => s.Equals("Ringing", StringComparison.OrdinalIgnoreCase)))
        {
            return CallLifecycle.Ringing;
        }

        return CallLifecycle.Dialing;
    }

    private static string ErrorText(Exception error)
    {
        var message = error.Message;
        return message.Length > 500 ? message[..500] : message;
    }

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

    internal sealed record OutboundParticipant(int? Id, long? CallId, string? Status);

    internal sealed record OutboundDevice(string Id, string? UserAgent);
}
