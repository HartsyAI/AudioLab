namespace AudioLab.Server.Tests;

public sealed class ManualTimeProviderTests
{
    [Fact]
    public void DisposedTimersCannotRearm()
    {
        ManualTimeProvider clock = new();
        ITimer timer = clock.CreateTimer(_ => Assert.Fail("A cancelled timer fired."), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        timer.Dispose();

        Assert.False(timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan));
        Assert.Equal(0, clock.PendingTimers);
        clock.Advance(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task DisposalDrainsAClaimedCallbackAndCancelsItsNextTick()
    {
        ManualTimeProvider clock = new();
        Task? drain = null;
        ITimer? timer = null;
        int calls = 0;
        timer = clock.CreateTimer(_ =>
        {
            calls++;
            Assert.True(timer!.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan));
            drain = timer.DisposeAsync().AsTask();
            Assert.False(drain.IsCompleted);
        }, null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, calls);
        Assert.NotNull(drain);
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(clock.NextTimerDelay);
    }
}
