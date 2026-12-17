using CallCenter.Core.Features.Auth;
using CallCenter.Realtime;
using Microsoft.AspNetCore.Http;

namespace CallCenter.Core.Tests;

public sealed class PreparationSeamsTests
{
    private sealed class FakeSessionSource : IRealtimeSessionSource
    {
        public RealtimeConnectionSession? Session { get; set; }

        public Task<RealtimeConnectionSession?> ResolveAsync(HttpContext context, CancellationToken ct) =>
            Task.FromResult(Session);
    }

    [Fact]
    public async Task Realtime_snapshot_endpoint_returns_session_messages()
    {
        var source = new FakeSessionSource
        {
            Session = new RealtimeConnectionSession(
                7,
                "Operator",
                [new { type = "hello" }, new { type = "telephony-status" }])
        };

        var result = await GetRealtimeSnapshot.Handle(
            new DefaultHttpContext(),
            source,
            CancellationToken.None);

        var ok = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.Ok<RealtimeSnapshotResponse>>(result);
        var snapshot = Assert.IsType<RealtimeSnapshotResponse>(ok.Value);
        Assert.Equal(2, snapshot.Messages.Count);
    }

    [Fact]
    public async Task Realtime_snapshot_endpoint_rejects_unactivated_operator()
    {
        var result = await GetRealtimeSnapshot.Handle(
            new DefaultHttpContext(),
            new FakeSessionSource(),
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status403Forbidden,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
