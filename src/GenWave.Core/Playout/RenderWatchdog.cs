namespace GenWave.Core.Playout;

/// <summary>
/// The "cancel my background render the moment the air needs the engine" watchdog the ad, crosstalk and safe-content
/// workers share (gh-#1026). One copy, so a fix to the poll, the cancel or the shutdown handling lands once.
/// </summary>
public static class RenderWatchdog
{
    /// <summary>
    /// Polls <paramref name="shouldYield"/> every <paramref name="interval"/> on <paramref name="timeProvider"/> and,
    /// the first time it reads true, calls <paramref name="onYield"/> (so the caller can tell a yield from its own
    /// budget timeout) and cancels <paramref name="work"/>. Returns without yielding once <paramref name="work"/> is
    /// already cancelled (the budget fired first), and exits cleanly when <paramref name="stop"/> fires: the work it
    /// watches has finished, or the host is stopping.
    /// </summary>
    public static async Task WatchAsync(
        TimeSpan interval, TimeProvider timeProvider, Func<bool> shouldYield, CancellationTokenSource work,
        Action? onYield, CancellationToken stop)
    {
        try
        {
            using var timer = new PeriodicTimer(interval, timeProvider);
            while (await timer.WaitForNextTickAsync(stop))
            {
                if (work.IsCancellationRequested)
                    return;

                if (shouldYield())
                {
                    onYield?.Invoke();
                    await work.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stop fired: the work finished first, or the host is stopping. Nothing left to interrupt.
        }
    }
}
