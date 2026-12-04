using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

public sealed record ActiveCallInfo(
    int Id,
    string? Caller,
    string? Callee,
    string? Status,
    DateTime? EstablishedAt);

/// <summary>
/// Low-level XAPI ActiveCalls reader (used by the shared ActiveCallsMonitor)
/// and Pbx.DropCall. ActiveCalls works for user extensions even when the Call
/// Control participant endpoint only exposes the application DN.
/// </summary>
public sealed class ActiveCallsService(
    ThreeCxTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    IOptions<TelephonyOptions> options,
    ILogger<ActiveCallsService> logger)
{
    public async Task<JsonElement?> GetActiveCallsAsync(CancellationToken ct)
    {
        var telephony = options.Value;

        try
        {
            using var response = await SendAsync(
                token =>
                {
                    var request = new HttpRequestMessage(
                        HttpMethod.Get,
                        $"https://{telephony.NormalizedHost}/xapi/v1/ActiveCalls");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    return request;
                },
                ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "ActiveCalls returned {Status}: {Body}",
                    (int)response.StatusCode,
                    body.Length > 300 ? body[..300] : body);
                return null;
            }

            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("value", out var value)
                && value.ValueKind == JsonValueKind.Array)
            {
                return value.Clone();
            }

            return document.RootElement.Clone();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not read XAPI ActiveCalls.");
            return null;
        }
    }

    public async Task<bool> DropCallAsync(int activeCallId, CancellationToken ct)
    {
        var telephony = options.Value;

        try
        {
            using var response = await SendAsync(
                token =>
                {
                    var request = new HttpRequestMessage(
                        HttpMethod.Post,
                        $"https://{telephony.NormalizedHost}/xapi/v1/ActiveCalls({activeCallId})/Pbx.DropCall")
                    {
                        Content = new StringContent("{}", Encoding.UTF8, "application/json")
                    };
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    return request;
                },
                ct);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                logger.LogWarning(
                    "DropCall({Id}) returned {Status}: {Body}",
                    activeCallId,
                    (int)response.StatusCode,
                    body.Length > 300 ? body[..300] : body);
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "DropCall({Id}) failed.", activeCallId);
            return false;
        }
    }

    /// <summary>
    /// Sends an XAPI request with the cached token. A single 401 triggers a
    /// conditional refresh and one retry, so a token rotated by another 3CX
    /// client does not leave the caller stuck on a dead token.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(
        Func<string, HttpRequestMessage> requestFactory,
        CancellationToken ct)
    {
        var token = await tokens.GetAsync(forceRefresh: false, ct);
        var response = await SendOnceAsync(requestFactory(token), ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        response.Dispose();
        var refreshed = await tokens.RefreshIfCurrentAsync(token, ct);
        return await SendOnceAsync(requestFactory(refreshed), ct);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpRequestMessage request,
        CancellationToken ct)
    {
        using (request)
        {
            using var client = httpClientFactory.CreateClient("threecx");
            return await client.SendAsync(request, ct);
        }
    }

    public static ActiveCallInfo? Find(
        JsonElement? calls,
        string extension,
        string? phone,
        bool allowPhoneOnly = false)
    {
        if (calls is not { ValueKind: JsonValueKind.Array } array)
        {
            return null;
        }

        var phoneDigits = Digits(phone);
        var extensionDigits = Digits(extension);
        ActiveCallInfo? extensionOnly = null;

        foreach (var call in array.EnumerateArray())
        {
            if (call.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!call.TryGetProperty("Id", out var idElement)
                || !idElement.TryGetInt32(out var id))
            {
                continue;
            }

            var caller = ReadString(call, "Caller");
            var callee = ReadString(call, "Callee");
            var status = ReadString(call, "Status");
            var established = ReadDate(call, "EstablishedAt");

            var info = new ActiveCallInfo(id, caller, callee, status, established);
            var callerDigits = Digits(caller);
            var calleeDigits = Digits(callee);

            var phoneMatch =
                (phoneDigits.Length > 0
                    && (EndsWith(callerDigits, phoneDigits) || EndsWith(calleeDigits, phoneDigits)));

            var extensionMatch =
                (extensionDigits.Length > 0
                    && (callerDigits == extensionDigits || calleeDigits == extensionDigits));

            // Require the operator's extension somewhere in the pair: a call
            // with only the caller number could be ringing on another DN/queue.
            if (phoneMatch && extensionMatch)
            {
                return info;
            }

            if (allowPhoneOnly && phoneMatch)
            {
                return info;
            }

            if (extensionMatch)
            {
                extensionOnly ??= info;
            }
        }

        return extensionOnly;
    }

    private static bool EndsWith(string value, string suffix)
    {
        if (value.Length == 0 || suffix.Length == 0)
        {
            return false;
        }

        var length = Math.Min(10, Math.Min(value.Length, suffix.Length));
        return value.EndsWith(suffix[^length..], StringComparison.Ordinal);
    }

    private static string Digits(string? value) =>
        new((value ?? string.Empty).Where(char.IsDigit).ToArray());

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTime? ReadDate(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && DateTime.TryParse(value.GetString(), out var date)
            ? date
            : null;
}
