using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

public interface ITelephonyGateway
{
    bool IsConnected { get; }
    Task<JsonElement?> RequestAsync(string path, object? data, CancellationToken ct);
}

/// <summary>
/// Holds the current Call Control connection so request handlers can use it
/// without depending on the hosted service. Also owns the status snapshot.
/// </summary>
public sealed class TelephonyGateway(IOptions<TelephonyOptions> options) : ITelephonyGateway
{
    private readonly object _gate = new();
    private CallControlConnection? _connection;
    private TelephonyStatusSnapshot _status = new(
        options.Value.Enabled,
        false,
        options.Value.ResolvedAppDn,
        options.Value.Extension,
        null,
        DateTime.UtcNow);

    public bool IsConnected
    {
        get
        {
            lock (_gate)
            {
                return _connection?.IsOpen == true;
            }
        }
    }

    public TelephonyStatusSnapshot Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    public Task<JsonElement?> RequestAsync(string path, object? data, CancellationToken ct)
    {
        CallControlConnection connection;
        lock (_gate)
        {
            connection = _connection
                ?? throw new TelephonyUnavailableException("3CX is not connected.");
        }

        return connection.RequestAsync(path, data, ct);
    }

    public void Attach(CallControlConnection? connection)
    {
        lock (_gate)
        {
            _connection = connection;
        }
    }

    public void SetStatus(bool connected, string? lastError)
    {
        lock (_gate)
        {
            _status = _status with
            {
                Connected = connected,
                LastError = lastError,
                UpdatedAtUtc = DateTime.UtcNow
            };
        }
    }
}

public sealed class TelephonyUnavailableException(string message) : Exception(message);

public sealed class ThreeCxException(string message, int? statusCode = null, object? payload = null)
    : Exception(message)
{
    public int? StatusCode { get; } = statusCode;
    public object? Payload { get; } = payload;
}
