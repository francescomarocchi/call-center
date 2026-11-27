using System.Text.Json;
using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Calls.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using CallCenter.Api.Features.Shared.Infrastructure.Realtime;
using CallCenter.Api.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Calls.Infrastructure;

/// <summary>
/// Places an outbound call from the operator's current extension and tracks it
/// to completion (polling `/callcontrol` like the Node PoC) while persisting
/// the call record and pushing state to the operator.
/// </summary>
public sealed class OutboundCallService(
    IServiceScopeFactory scopes,
    ThreeCxTokenProvider tokens,
    ActiveCallsService activeCalls,
    RealtimeConnections realtime,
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
                tokens.Clear();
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
            await connection.SendAsync(
                $"/callcontrol/{extension}/makecall",
                new { destination = caseFile.Phone },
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
                var active = await activeCalls.GetActiveCallsAsync(timeout.Token);
                if (active is not null)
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
}
