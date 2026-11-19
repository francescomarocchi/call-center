using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using CallCenter.Api.Features.Shared.Infrastructure.Serialization;

namespace CallCenter.Api.Features.Shared.Infrastructure.Realtime;

/// <summary>
/// Registry of authenticated operator sockets. Messages are addressed to one
/// operator (incoming calls) or broadcast (status/alerts).
/// </summary>
public sealed class RealtimeConnections
{
    public static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }

    private readonly ConcurrentDictionary<Guid, Client> _clients = new();

    public int Count => _clients.Count;

    public Guid Add(int operatorId, WebSocket socket)
    {
        var id = Guid.NewGuid();
        _clients[id] = new Client(operatorId, socket);
        return id;
    }

    public void Remove(Guid connectionId) => _clients.TryRemove(connectionId, out _);

    public bool HasOperator(int operatorId) =>
        _clients.Values.Any(x => x.OperatorId == operatorId);

    public Task SendToConnectionAsync(Guid connectionId, object payload, CancellationToken ct)
    {
        return _clients.TryGetValue(connectionId, out var client)
            ? client.SendAsync(payload, ct)
            : Task.CompletedTask;
    }

    public Task SendToOperatorAsync(int operatorId, object payload, CancellationToken ct)
    {
        var targets = _clients.Values.Where(x => x.OperatorId == operatorId).ToArray();
        return Task.WhenAll(targets.Select(client => client.SendAsync(payload, ct)));
    }

    public Task BroadcastAsync(object payload, CancellationToken ct) =>
        Task.WhenAll(_clients.Values.Select(client => client.SendAsync(payload, ct)));

    private sealed class Client(int operatorId, WebSocket socket)
    {
        private readonly SemaphoreSlim _lock = new(1, 1);

        public int OperatorId { get; } = operatorId;

        public async Task SendAsync(object payload, CancellationToken ct)
        {
            if (socket.State != WebSocketState.Open)
            {
                return;
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
            await _lock.WaitAsync(ct);
            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // A broken socket is removed by the hub when its receive loop ends.
            }
            finally
            {
                _lock.Release();
            }
        }

    }
}
