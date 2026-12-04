using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Settings.Infrastructure;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using CallCenter.Api.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Calls.Infrastructure;

/// <summary>
/// Places an outbound call from the operator's current extension and tracks it
/// to completion through the shared ActiveCalls snapshot (the call socket is the
/// fallback when that snapshot is stale) while persisting the record and pushing
/// state to the operator.
/// </summary>
public sealed class OutboundCallService(
    IServiceScopeFactory scopes,
    ThreeCxTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    ActiveCallsMonitor activeCalls,
    RealtimeConnections realtime,
    OperatorWorkState workState,
    RuntimeSettings runtime,
    IOptions<TelephonyOptions> options,
    ILogger<OutboundCallService> logger)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan NoLegGrace = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(30);

    public async Task<CallRecord> StartAsync(
        Operator op,
        string extension,
        CaseFile caseFile,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var record = new CallRecord
        {
            CaseId = caseFile.Id,
            InsuranceId = caseFile.InsuranceId,
            OperatorId = op.Id,
            Direction = CallDirection.Outbound,
            Status = CallLifecycle.Dialing,
            Phone = caseFile.Phone,
            Extension = extension,
            StartedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CallCenterDbContext>();
            db.CallRecords.Add(record);
            await db.SaveChangesAsync(ct);
        }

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
                await UpdateAsync(record.Id, CallLifecycle.Failed, null, DateTime.UtcNow, 0, null, ErrorText(second), ct);
                throw new ThreeCxException($"Could not open a 3CX call socket: {ErrorText(second)}", null, first);
            }
        }

        try
        {
            // 3CX's legacy "/callcontrol/{dn}/makecall" can return
            // "call transfer failed" after ringing the operator. The
            // device-specific endpoint is the reliable form, and doing it
            // over HTTP lets us inspect 3CX's actual response.
            const int makeCallTimeoutSeconds = 60;
            var device = await ResolveOutboundDeviceAsync(extension, record.Id, ct);
            await SendMakeCallAsync(
                extension,
                device?.Id,
                caseFile.Phone,
                record.Id,
                makeCallTimeoutSeconds,
                ct);
        }
        catch (Exception ex)
        {
            await UpdateAsync(record.Id, CallLifecycle.Failed, null, DateTime.UtcNow, 0, null, ErrorText(ex), ct);
            await connection.DisposeAsync();
            throw new ThreeCxException($"3CX rejected the outbound call: {ErrorText(ex)}");
        }

        await realtime.SendToOperatorAsync(
            op.Id,
            new
            {
                type = "outbound-call",
                call = new
                {
                    recordId = record.Id,
                    caseId = caseFile.Id,
                    externalRef = caseFile.ExternalRef,
                    firstName = caseFile.FirstName,
                    lastName = caseFile.LastName,
                    phone = caseFile.Phone,
                    extension,
                    status = CallLifecycle.Dialing.ToString(),
                    startedAtUtc = record.StartedAtUtc
                }
            },
            ct);

        _ = Task.Run(
            () => TrackAsync(
                connection,
                record.Id,
                op.Id,
                extension,
                caseFile.Phone,
                CancellationToken.None),
            CancellationToken.None);
        return record;
    }

    private async Task TrackAsync(
        CallControlConnection connection,
        long recordId,
        int operatorId,
        string extension,
        string phone,
        CancellationToken appStopping)
    {
        using var lease = activeCalls.Subscribe();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(appStopping);
        timeout.CancelAfter(MaxDuration);

        var runTask = connection.RunAsync(_ => ValueTask.CompletedTask, timeout.Token);
        var seenLegs = false;
        var answeredAt = (DateTime?)null;
        var lastStatus = CallLifecycle.Dialing;
        var noLegSince = DateTime.UtcNow;
        long? callId = null;
        var failed = false;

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

                        if (DateTime.UtcNow - noLegSince > NoLegGrace)
                        {
                            failed = true;
                            break;
                        }

                        continue;
                    }

                    seenLegs = true;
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

                    if (DateTime.UtcNow - noLegSince > NoLegGrace)
                    {
                        failed = true;
                        break;
                    }

                    continue;
                }

                seenLegs = true;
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
                failed ? "Call did not connect." : null,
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
                workState.BeginWrapUp(
                    operatorId,
                    TimeSpan.FromSeconds(runtime.WrapUpSeconds));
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

    private async Task<OutboundDevice?> ResolveOutboundDeviceAsync(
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
                return null;
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("value", out var value))
            {
                root = value;
            }

            if (root.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var devices = new List<OutboundDevice>();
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

            logger.LogInformation(
                "Outbound {RecordId}: {Count} device(s) on {Extension}: {Devices}",
                recordId,
                devices.Count,
                extension,
                string.Join("; ", devices.Select(x => $"{x.Id} ({x.UserAgent ?? "?"})")));

            var selected = devices.FirstOrDefault(IsDesktopDevice)
                ?? devices.FirstOrDefault();
            if (selected is not null)
            {
                logger.LogInformation(
                    "Outbound {RecordId}: selected device {DeviceId} ({UserAgent}).",
                    recordId,
                    selected.Id,
                    selected.UserAgent ?? "?");
            }

            return selected;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Outbound {RecordId}: could not read devices for {Extension}.",
                recordId,
                extension);
            return null;
        }
    }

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

    private async Task SendMakeCallAsync(
        string extension,
        string? deviceId,
        string destination,
        long recordId,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var token = await tokens.GetAsync(forceRefresh: false, ct);
        using var client = httpClientFactory.CreateClient("threecx");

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
            "Outbound {RecordId}: makecall accepted from {Extension} via {Target} to {Phone} ({Status}): {Body}",
            recordId,
            extension,
            deviceId ?? "legacy DN",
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

    private sealed record OutboundDevice(string Id, string? UserAgent);
}
