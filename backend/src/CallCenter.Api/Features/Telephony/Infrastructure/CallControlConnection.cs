using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CallCenter.Api.Features.Shared.Domain;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

public sealed record ParticipantEvent(string Dn, int ParticipantId, bool Upserted);

internal sealed record CallControlPacket(int EventType, string? Entity, JsonElement? AttachedData);

/// <summary>
/// Adapter around the 3CX Call Control WebSocket: envelope, RequestID
/// correlation, timeouts, event parsing and teardown. Ported from the Node PoC.
/// </summary>
public sealed class CallControlConnection : IAsyncDisposable
{
    private const int ParticipantUpsertedEventType = 0;
    private const int ParticipantRemovedEventType = 1;
    private const int ResponseEventType = 4;
    private const int HttpSuccessMinimum = 200;
    private const int HttpSuccessMaximumExclusive = 300;
    private const int HttpNotFound = 404;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex EntityPattern = new(
        @"^/callcontrol/([^/]+)/participants/(\d+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ClientWebSocket _socket;
    private readonly ConcurrentDictionary<string, PendingRequest> _pending = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly int _requestTimeoutMs;
    private readonly int _closeTimeoutMs;
    private int _counter;

    private CallControlConnection(ClientWebSocket socket, int requestTimeoutMs, int closeTimeoutMs)
    {
        _socket = socket;
        _requestTimeoutMs = requestTimeoutMs;
        _closeTimeoutMs = closeTimeoutMs;
    }

    public bool IsOpen => _socket.State == WebSocketState.Open;

    public int PendingCount => _pending.Count;

    public static async Task<CallControlConnection> OpenAsync(
        ThreeCxTokenProvider tokens,
        TelephonyOptions options,
        CancellationToken ct,
        bool forceRefresh = true)
    {
        var token = await tokens.GetAsync(forceRefresh, ct);
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        try
        {
            socket.Options.SetRequestHeader("Origin", $"https://{options.NormalizedHost}");
        }
        catch (ArgumentException)
        {
            // Origin is not always accepted as a custom header; it is not required.
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(options.ConnectTimeoutMs);
            await socket.ConnectAsync(
                new Uri($"wss://{options.NormalizedHost}/callcontrol/ws"),
                timeout.Token);
        }
        catch
        {
            await tokens.ClearIfCurrentAsync(token, CancellationToken.None);
            socket.Dispose();
            throw;
        }

        return new CallControlConnection(
            socket,
            options.RequestTimeoutMs,
            options.CloseTimeoutMs);
    }

    public async Task RunAsync(
        Func<ParticipantEvent, ValueTask> onEvent,
        CancellationToken ct)
    {
        var buffer = new byte[AppLimits.RealtimeBufferBytes];
        using var message = new MemoryStream();

        try
        {
            while (!ct.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                var result = await _socket.ReceiveAsync(buffer.AsMemory(), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    continue;
                }

                var packet = message.ToArray();
                message.SetLength(0);
                await HandlePacketAsync(packet, onEvent, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (WebSocketException ex)
        {
            throw new ThreeCxException($"3CX WebSocket closed: {ex.Message}");
        }
        finally
        {
            FailAll(new ThreeCxException("3CX WebSocket closed."));
        }
    }

    public async Task SendAsync(string path, object? data, CancellationToken ct)
    {
        if (!IsOpen)
        {
            throw new TelephonyUnavailableException("3CX WebSocket is not connected.");
        }

        var payload = new Dictionary<string, object?> { ["Path"] = path };
        if (data is not null)
        {
            payload["RequestData"] = data;
        }

        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));

        await _sendLock.WaitAsync(ct);
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken: ct);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task<JsonElement?> RequestAsync(string path, object? data, CancellationToken ct)
    {
        if (!IsOpen)
        {
            throw new TelephonyUnavailableException("3CX WebSocket is not connected.");
        }

        var requestId = $"req-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Interlocked.Increment(ref _counter)}";
        var completion = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[requestId] = new PendingRequest(completion, path);

        try
        {
            var payload = new Dictionary<string, object?>
            {
                ["RequestID"] = requestId,
                ["Path"] = path
            };
            if (data is not null)
            {
                payload["RequestData"] = data;
            }

            var json = JsonSerializer.Serialize(payload, JsonOptions);
            var bytes = Encoding.UTF8.GetBytes(json);

            await _sendLock.WaitAsync(ct);
            try
            {
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken: ct);
            }
            finally
            {
                _sendLock.Release();
            }

            return await completion.Task.WaitAsync(TimeSpan.FromMilliseconds(_requestTimeoutMs), ct);
        }
        catch (TimeoutException)
        {
            throw new ThreeCxException($"3CX did not answer '{path}' within {_requestTimeoutMs} ms.");
        }
        finally
        {
            _pending.TryRemove(requestId, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        FailAll(new ThreeCxException("3CX connection disposed."));
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(_closeTimeoutMs);
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "shutdown", timeout.Token);
            }
        }
        catch
        {
            // Best effort.
        }

        _socket.Dispose();
        _sendLock.Dispose();
    }

    internal static CallControlPacket? ParsePacket(byte[] packet)
    {
        try
        {
            using var document = JsonDocument.Parse(packet);
            if (!document.RootElement.TryGetProperty("event", out var packetEvent)
                || packetEvent.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var eventType = packetEvent.TryGetProperty("event_type", out var typeElement)
                && typeElement.TryGetInt32(out var type)
                    ? type
                    : -1;

            var entity = packetEvent.TryGetProperty("entity", out var entityElement)
                && entityElement.ValueKind == JsonValueKind.String
                    ? entityElement.GetString()
                    : null;

            JsonElement? attachedData = null;
            if (packetEvent.TryGetProperty("attached_data", out var attached)
                && attached.ValueKind == JsonValueKind.Object)
            {
                attachedData = attached.Clone();
            }

            return new CallControlPacket(eventType, entity, attachedData);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static bool TryParseParticipantEntity(
        string? path,
        out string dn,
        out int participantId)
    {
        dn = string.Empty;
        participantId = 0;

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var match = EntityPattern.Match(path);
        if (!match.Success)
        {
            return false;
        }

        dn = match.Groups[1].Value;
        participantId = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return true;
    }

    private async Task HandlePacketAsync(
        byte[] packet,
        Func<ParticipantEvent, ValueTask> onEvent,
        CancellationToken ct)
    {
        var parsed = ParsePacket(packet);
        if (parsed is null)
        {
            return;
        }

        if (parsed.EventType == ResponseEventType && parsed.AttachedData is { } attached)
        {
            CompleteRequest(attached);
            return;
        }

        if (parsed.Entity is null
            || !TryParseParticipantEntity(parsed.Entity, out var dn, out var participantId))
        {
            return;
        }

        if (parsed.EventType == ParticipantUpsertedEventType)
        {
            await onEvent(new ParticipantEvent(dn, participantId, Upserted: true));
        }
        else if (parsed.EventType == ParticipantRemovedEventType)
        {
            await onEvent(new ParticipantEvent(dn, participantId, Upserted: false));
        }
    }

    private void CompleteRequest(JsonElement attached)
    {
        if (!attached.TryGetProperty("RequestID", out var idElement)
            || idElement.ValueKind != JsonValueKind.String)
        {
            return;
        }

        var requestId = idElement.GetString()!;
        if (!_pending.TryRemove(requestId, out var pending))
        {
            return;
        }

        var path = attached.TryGetProperty("Path", out var pathElement)
            ? pathElement.GetString()
            : pending.Path;

        var statusCode = attached.TryGetProperty("StatusCode", out var statusElement)
            && statusElement.TryGetInt32(out var status)
                ? status
                : 0;

        JsonElement? response = null;
        if (attached.TryGetProperty("Response", out var responseElement)
            && responseElement.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
        {
            response = responseElement.Clone();
        }

        var finalStatus = response is { ValueKind: JsonValueKind.Object } value
            && value.TryGetProperty("finalstatus", out var finalElement)
                ? finalElement.GetString()
                : null;

        if (statusCode is >= HttpSuccessMinimum and < HttpSuccessMaximumExclusive
            && (finalStatus is null || finalStatus.Equals("Success", StringComparison.OrdinalIgnoreCase)))
        {
            pending.Completion.TrySetResult(response);
            return;
        }

        if (statusCode == HttpNotFound &&
            path?.EndsWith("/drop", StringComparison.Ordinal) == true)
        {
            pending.Completion.TrySetResult(null);
            return;
        }

        string? detail = null;
        if (response is { ValueKind: JsonValueKind.Object } body
            && body.TryGetProperty("reasontext", out var reasonElement))
        {
            detail = reasonElement.GetString();
        }
        else if (response is { } other)
        {
            detail = other.ToString();
        }

        pending.Completion.TrySetException(new ThreeCxException(
            $"{detail ?? "3CX rejected the command"} (HTTP {statusCode})",
            statusCode,
            response));
    }

    private void FailAll(Exception error)
    {
        foreach (var key in _pending.Keys)
        {
            if (_pending.TryRemove(key, out var pending))
            {
                pending.Completion.TrySetException(error);
            }
        }
    }

    private sealed record PendingRequest(TaskCompletionSource<JsonElement?> Completion, string Path);
}
