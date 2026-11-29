using System.Net.Http.Headers;
using System.Text.Json;
using CallCenter.Api.Features.Shared.Domain;
using Microsoft.Extensions.Options;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

/// <summary>
/// OAuth client-credentials token for 3CX. There must be only one issuer:
/// 3CX invalidates older tokens when it issues a new one for the same client.
/// </summary>
public sealed class ThreeCxTokenProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<TelephonyOptions> options,
    ILogger<ThreeCxTokenProvider> logger)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

    public bool HasToken => _token is not null;

    public void Clear()
    {
        _token = null;
        _expiresAt = DateTimeOffset.MinValue;
    }

    public async Task<string> GetAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh &&
            _token is not null &&
            DateTimeOffset.UtcNow <
            _expiresAt - TimeSpan.FromMinutes(AppLimits.TokenExpiryMarginMinutes))
        {
            return _token;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (!forceRefresh &&
            _token is not null &&
            DateTimeOffset.UtcNow <
            _expiresAt - TimeSpan.FromMinutes(AppLimits.TokenExpiryMarginMinutes))
            {
                return _token!;
            }

            var telephony = options.Value;
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = telephony.ClientId,
                ["client_secret"] = telephony.ClientSecret
            };
            if (!string.IsNullOrWhiteSpace(telephony.Scope))
            {
                form["scope"] = telephony.Scope;
            }

            using var client = httpClientFactory.CreateClient("threecx");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(telephony.TokenTimeoutMs));

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://{telephony.NormalizedHost}/connect/token")
            {
                Content = new FormUrlEncodedContent(form)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

            using var response = await client.SendAsync(request, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                var detail = body.Length > 0 && !body.TrimStart().StartsWith('<')
                    ? $": {body[..Math.Min(body.Length, AppLimits.TokenErrorPreviewLength)]}"
                    : string.Empty;
                throw new ThreeCxException(
                    $"3CX rejected the credentials or scope ({(int)response.StatusCode}){detail}",
                    (int)response.StatusCode);
            }

            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("access_token", out var tokenElement))
            {
                throw new ThreeCxException("3CX token response has no access_token.");
            }

            var expiresIn = document.RootElement.TryGetProperty("expires_in", out var expiresElement)
                && expiresElement.TryGetInt32(out var seconds)
                    ? seconds
                    : AppLimits.DefaultTokenLifetimeSeconds;

            _token = tokenElement.GetString();
            _expiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn);
            logger.LogInformation("3CX token acquired (expires in {Seconds}s).", expiresIn);
            return _token!;
        }
        finally
        {
            _lock.Release();
        }
    }
}
