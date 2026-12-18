// SnapshotCache — a load that raced a Clear is returned to its caller but never cached (T826 review). No database: the loader is a delegate.

using GenWave.MediaLibrary.Station;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureSnapshotCacheRacedLoad
{
    public sealed class ScenarioAClearLandsDuringALoad
    {
        [Fact]
        public async Task TheNextReadLoadsAgain()
        {
            var loads = 0;
            var release = new TaskCompletionSource();
            var cache = new SnapshotCache<string>(async _ =>
            {
                var number = Interlocked.Increment(ref loads);
                if (number == 1)
                {
                    await release.Task;
                }

                return $"load {number}";
            });

            var racing = cache.GetAsync(CancellationToken.None).AsTask();
            cache.Clear();
            release.SetResult();
            await racing;

            Assert.Equal("load 2", await cache.GetAsync(CancellationToken.None));
        }

        [Fact]
        public async Task TheRacingCallerStillGetsItsOwnLoad()
        {
            var release = new TaskCompletionSource();
            var cache = new SnapshotCache<string>(async _ =>
            {
                await release.Task;
                return "stale";
            });

            var racing = cache.GetAsync(CancellationToken.None).AsTask();
            cache.Clear();
            release.SetResult();

            Assert.Equal("stale", await racing);
        }
    }

    public sealed class ScenarioNoClearLands
    {
        [Fact]
        public async Task TheLoadIsCached()
        {
            var loads = 0;
            var cache = new SnapshotCache<string>(_ => Task.FromResult($"load {Interlocked.Increment(ref loads)}"));

            await cache.GetAsync(CancellationToken.None);

            Assert.Equal("load 1", await cache.GetAsync(CancellationToken.None));
        }
    }
}
