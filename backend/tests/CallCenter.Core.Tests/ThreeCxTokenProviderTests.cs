using System.Net;
using System.Text;
using System.Text.Json;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Tests;

public sealed class ThreeCxTokenProviderTests
{
    [Fact]
    public async Task GetAsync_reuses_the_cached_token()
    {
        var handler = new TokenHandler();
        var provider = CreateProvider(handler);

        var first = await provider.GetAsync(forceRefresh: false, CancellationToken.None);
        var second = await provider.GetAsync(forceRefresh: false, CancellationToken.None);

        Assert.Equal("token-1", first);
        Assert.Equal(first, second);
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task RefreshIfCurrent_reuses_a_token_refreshed_by_another_request()
    {
        var handler = new TokenHandler();
        var provider = CreateProvider(handler);

        var first = await provider.GetAsync(forceRefresh: false, CancellationToken.None);
        var refreshed = await provider.RefreshIfCurrentAsync(first, CancellationToken.None);
        var reused = await provider.RefreshIfCurrentAsync(first, CancellationToken.None);

        Assert.Equal("token-1", first);
        Assert.Equal("token-2", refreshed);
        Assert.Equal(refreshed, reused);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task ClearIfCurrent_does_not_clear_a_newer_token()
    {
        var handler = new TokenHandler();
        var provider = CreateProvider(handler);

        var first = await provider.GetAsync(forceRefresh: false, CancellationToken.None);
        var refreshed = await provider.RefreshIfCurrentAsync(first, CancellationToken.None);

        await provider.ClearIfCurrentAsync(first, CancellationToken.None);

        var stillValid = await provider.GetAsync(forceRefresh: false, CancellationToken.None);
        Assert.Equal(refreshed, stillValid);
        Assert.Equal(2, handler.Requests);
    }

    private static ThreeCxTokenProvider CreateProvider(TokenHandler handler)
    {
        var options = Options.Create(new TelephonyOptions
        {
            Host = "pbx.example.test",
            ClientId = "test-client",
            ClientSecret = "test-secret",
            Scope = "xapi"
        });

        return new ThreeCxTokenProvider(
            new StubHttpClientFactory(handler),
            options,
            NullLogger<ThreeCxTokenProvider>.Instance);
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class TokenHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests++;
            var body = JsonSerializer.Serialize(new
            {
                access_token = $"token-{Requests}",
                token_type = "Bearer",
                expires_in = 3_600
            });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }
}
