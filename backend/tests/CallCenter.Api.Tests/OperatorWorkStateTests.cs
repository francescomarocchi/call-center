using CallCenter.Api.Features.Telephony.Infrastructure;

namespace CallCenter.Api.Tests;

public sealed class OperatorWorkStateTests
{
    [Fact]
    public void Begin_and_end_control_the_wrap_up_window()
    {
        var state = new OperatorWorkState();

        state.BeginWrapUp(10, TimeSpan.FromMinutes(2));

        Assert.True(state.IsWrappingUp(10));
        Assert.NotNull(state.WrapUpUntil(10));

        state.EndWrapUp(10);

        Assert.False(state.IsWrappingUp(10));
        Assert.Null(state.WrapUpUntil(10));
    }

    [Fact]
    public async Task The_wrap_up_window_expires()
    {
        var state = new OperatorWorkState();
        state.BeginWrapUp(10, TimeSpan.FromMilliseconds(50));

        await Task.Delay(80);

        Assert.False(state.IsWrappingUp(10));
    }

    [Fact]
    public void Zero_duration_does_not_block_the_operator()
    {
        var state = new OperatorWorkState();

        state.BeginWrapUp(10, TimeSpan.Zero);

        Assert.False(state.IsWrappingUp(10));
    }
}
