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

    /// <summary>
    /// Clears the cached token only if it is still the one the caller used.
    /// This avoids deleting a token that another request has just refreshed.
    /// </summary>
    public async Task ClearIfCurrentAsync(string? token, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (token is null || _token is null || string.Equals(_token, token, StringComparison.Ordinal))
            {
                Clear();
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<string> GetAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh && HasUsableToken)
        {
            return _token!;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (!forceRefresh && HasUsableToken)
            {
                return _token!;
            }

            return await AcquireLockedAsync(ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Refreshes only when the caller's token is still current. If another
    /// request already refreshed it, the current token is returned instead of
    /// issuing another token and invalidating the fresh one.
    /// </summary>
    public async Task<string> RefreshIfCurrentAsync(string? staleToken, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (HasUsableToken
                && _token is not null
                && !string.Equals(_token, staleToken, StringComparison.Ordinal))
            {
                return _token;
            }

            return await AcquireLockedAsync(ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    private bool HasUsableToken =>
        _token is not null &&
        DateTimeOffset.UtcNow <
        _expiresAt - TimeSpan.FromMinutes(AppLimits.TokenExpiryMarginMinutes);

    private async Task<string> AcquireLockedAsync(CancellationToken ct)
    {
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
}
