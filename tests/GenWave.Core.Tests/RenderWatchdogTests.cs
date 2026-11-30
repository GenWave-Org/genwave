using GenWave.Core.Playout;
using Microsoft.Extensions.Time.Testing;

namespace GenWave.Core.Tests;

// gh-#1026: the one watchdog the ad, crosstalk and safe-content workers share. Each worker keeps its own facts too.
public sealed class RenderWatchdogTests
{
    static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    readonly FakeTimeProvider time = new();
    readonly CancellationTokenSource work = new();
    readonly CancellationTokenSource stop = new();

    [Fact]
    public async Task ItCancelsTheWorkAndFlagsTheYieldOnTheFirstTickThatSaysYield()
    {
        var yieldNow = false;
        var flagged = 0;
        var watch = RenderWatchdog.WatchAsync(Interval, time, () => yieldNow, work, () => flagged++, stop.Token);

        time.Advance(Interval);
        Assert.False(work.IsCancellationRequested);

        yieldNow = true;
        time.Advance(Interval);
        await watch.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(work.IsCancellationRequested);
        Assert.Equal(1, flagged);
    }

    [Fact]
    public async Task ItLeavesTheWorkAloneAndEndsQuietlyWhenStopped()
    {
        var watch = RenderWatchdog.WatchAsync(Interval, time, () => false, work, onYield: null, stop.Token);

        time.Advance(Interval);
        await stop.CancelAsync();
        await watch.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(work.IsCancellationRequested);
    }

    [Fact]
    public async Task ItDoesNotClaimAYieldWhenTheWorkWasAlreadyCancelled()
    {
        var flagged = 0;
        var watch = RenderWatchdog.WatchAsync(Interval, time, () => true, work, () => flagged++, stop.Token);

        await work.CancelAsync();
        time.Advance(Interval);
        await watch.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, flagged);
    }

    [Fact]
    public async Task ItNeverAsksBeforeTheFirstInterval()
    {
        var asked = 0;
        var watch = RenderWatchdog.WatchAsync(Interval, time, () => { asked++; return false; }, work, onYield: null, stop.Token);

        time.Advance(Interval - TimeSpan.FromMilliseconds(1));
        await stop.CancelAsync();
        await watch.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, asked);
    }
}
