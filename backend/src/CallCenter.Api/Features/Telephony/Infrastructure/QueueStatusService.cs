using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

public interface IQueueStatusService
{
    Task<bool> SetQueueStatusAsync(string extension, bool loggedIn, CancellationToken ct);
}

/// <summary>
/// Logs an extension in or out of its 3CX queues through XAPI. This is what
/// stops 3CX from delivering queue calls while the operator is paused; the
/// app-side pause only controls calls routed by this backend.
/// </summary>
public sealed class QueueStatusService(
    ThreeCxTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    IOptions<TelephonyOptions> options,
    ILogger<QueueStatusService> logger) : IQueueStatusService
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    public async Task<bool> SetQueueStatusAsync(
        string extension,
        bool loggedIn,
        CancellationToken ct)
    {
        var telephony = options.Value;
        if (!telephony.IsConfigured || string.IsNullOrWhiteSpace(extension))
        {
            return true;
        }

        var status = loggedIn ? "LoggedIn" : "LoggedOut";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        var requestToken = timeout.Token;

        try
        {
            var token = await tokens.GetAsync(forceRefresh: false, requestToken);
            using var client = httpClientFactory.CreateClient("threecx");

            if (await PatchAsync(client, token, extension, status, requestToken))
            {
                logger.LogInformation(
                    "3CX queue status for {Extension} set to {Status}.",
                    extension,
                    status);
                return true;
            }

            // Some PBXs use the numeric user id rather than the extension in
            // the Users({id}) path. Resolve it and retry once.
            var userId = await ResolveUserIdAsync(client, token, extension, requestToken);
            if (!string.IsNullOrWhiteSpace(userId)
                && !string.Equals(userId, extension, StringComparison.Ordinal)
                && await PatchAsync(client, token, userId, status, requestToken))
            {
                logger.LogInformation(
                    "3CX queue status for {Extension} (user {UserId}) set to {Status}.",
                    extension,
                    userId,
                    status);
                return true;
            }

            logger.LogWarning(
                "Could not set 3CX queue status for {Extension} to {Status}.",
                extension,
                status);
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(
                "3CX queue status request for {Extension} timed out.",
                extension);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Could not set 3CX queue status for {Extension} to {Status}.",
                extension,
                status);
            return false;
        }
    }

    private async Task<bool> PatchAsync(
        HttpClient client,
        string token,
        string userId,
        string status,
        CancellationToken ct)
    {
        var telephony = options.Value;
        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            $"https://{telephony.NormalizedHost}/xapi/v1/Users({Uri.EscapeDataString(userId)})")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { QueueStatus = status }),
                Encoding.UTF8,
                "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
        {
            return true;
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        logger.LogDebug(
            "PATCH /xapi/v1/Users({UserId}) returned {Status}: {Body}",
            userId,
            (int)response.StatusCode,
            body.Length > 300 ? body[..300] : body);
        return false;
    }

    private async Task<string?> ResolveUserIdAsync(
        HttpClient client,
        string token,
        string extension,
        CancellationToken ct)
    {
        var telephony = options.Value;
        var filter = Uri.EscapeDataString($"Number eq '{extension}'");
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://{telephony.NormalizedHost}/xapi/v1/Users?$filter={filter}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("value", out var value)
            || value.ValueKind != JsonValueKind.Array
            || value.GetArrayLength() == 0)
        {
            return null;
        }

        var first = value[0];
        if (first.TryGetProperty("Number", out var number)
            && !string.Equals(number.ToString(), extension, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!first.TryGetProperty("Id", out var id))
        {
            return null;
        }

        return id.ValueKind switch
        {
            JsonValueKind.String => id.GetString(),
            JsonValueKind.Number => id.GetRawText(),
            _ => null
        };
    }
}
