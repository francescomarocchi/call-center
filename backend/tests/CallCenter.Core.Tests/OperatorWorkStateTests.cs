using CallCenter.Core.Features.Shared.Infrastructure.State;
using CallCenter.Core.Features.Telephony.Infrastructure;

namespace CallCenter.Core.Tests;

public sealed class OperatorWorkStateTests
{
    [Fact]
    public async Task Begin_and_end_control_the_wrap_up_window()
    {
        var state = new OperatorWorkState(new InMemorySharedStateStore());

        await state.BeginWrapUpAsync(10, TimeSpan.FromMinutes(2));

        Assert.True(await state.IsWrappingUpAsync(10));
        Assert.NotNull(await state.WrapUpUntilAsync(10));

        await state.EndWrapUpAsync(10);

        Assert.False(await state.IsWrappingUpAsync(10));
        Assert.Null(await state.WrapUpUntilAsync(10));
    }

    [Fact]
    public async Task The_wrap_up_window_expires()
    {
        var state = new OperatorWorkState(new InMemorySharedStateStore());
        await state.BeginWrapUpAsync(10, TimeSpan.FromMilliseconds(50));

        await Task.Delay(80);

        Assert.False(await state.IsWrappingUpAsync(10));
    }

    [Fact]
    public async Task Zero_duration_does_not_block_the_operator()
    {
        var state = new OperatorWorkState(new InMemorySharedStateStore());

        await state.BeginWrapUpAsync(10, TimeSpan.Zero);

        Assert.False(await state.IsWrappingUpAsync(10));
    }
}
