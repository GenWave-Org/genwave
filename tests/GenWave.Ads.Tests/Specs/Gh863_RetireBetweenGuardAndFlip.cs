// gh-#863 — every ad flip-on reads "still ready on this row" and then flips. An operator retire that
// lands between the two would leave the retired spot's row airable for good (the ad picker has no
// ad_spot join). Each path re-reads after the flip and switches the row back off. The retire is
// injected through FakeAuthoredCatalogWriter.BeforeSetEligible, i.e. after the guard passed.

namespace GenWave.Ads.Tests.Specs;

using GenWave.Ads.Tests.Fakes;
using GenWave.Ads.Tests.Support;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

public static class Gh863FeatureARetireBetweenGuardAndFlipLeavesTheRowOff
{
    static readonly DateTimeOffset Now = new(2026, 9, 25, 12, 0, 0, TimeSpan.Zero);

    /// <summary>FakeCastSegmentAuthor's default render lands on this media id.</summary>
    const long NewMediaId = 4200;

    static Task Tick(AdSpotWorkerHarness.Harness harness) =>
        harness.Worker.TickOnceAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    /// <summary>Retires the spot on the first flip-on only.</summary>
    static Func<long, bool, Task> RetireSpotOnFlipOn(AdSpotWorkerHarness.Harness harness, long spotId)
    {
        var done = false;
        return async (_, eligible) =>
        {
            if (!eligible || done) return;
            done = true;
            var current = harness.Store.Spots.Single(s => s.Id == spotId);
            var retired = await harness.Store.RetireAsync(spotId, current.Version, CancellationToken.None);
            if (retired.Result != AdSpotWriteResult.Updated)
                throw new InvalidOperationException("arrange: retiring the spot did not apply");
        };
    }

    public sealed class ScenarioTheConfirmDrain : IAsyncLifetime
    {
        readonly AdSpotWorkerHarness.Harness harness = AdSpotWorkerHarness.Build(Now);

        public async Task InitializeAsync()
        {
            // Given a stale re-render whose new-media flip threw, so the confirm drain owns it...
            harness.Store.AddSpot(1, AdState.Ready, mediaId: 500, stateChangedAt: Now.UtcDateTime.AddHours(-1), renderVersion: 0);
            harness.AdminLookup.Add(500, AdSpotWorkerHarness.MakeMediaRow(500, eligible: true), harness.AdsLibraryId);
            harness.CatalogWriter.ThrowOnSetEligible.Add(NewMediaId);
            await Tick(harness);
            harness.CatalogWriter.ThrowOnSetEligible.Remove(NewMediaId);

            // When the operator retires the spot after the drain's guard but before its flip...
            harness.CatalogWriter.BeforeSetEligible = RetireSpotOnFlipOn(harness, 1);
            await Tick(harness);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheFlipOnHappened() => Assert.Contains((NewMediaId, true), harness.CatalogWriter.SetEligibleHistory);

        [Fact]
        public void TheNewRowEndsSwitchedOff() =>
            Assert.Equal((NewMediaId, false), harness.CatalogWriter.SetEligibleHistory.Last(h => h.MediaId == NewMediaId));
    }

    public sealed class ScenarioTheReadyRepairPass : IAsyncLifetime
    {
        readonly AdSpotWorkerHarness.Harness harness = AdSpotWorkerHarness.Build(Now);

        public async Task InitializeAsync()
        {
            // Given a ready spot whose row is still off, inside the repair window...
            harness.Store.AddSpot(1, AdState.Ready, mediaId: 900, stateChangedAt: Now.UtcDateTime.AddMinutes(-1));
            harness.AdminLookup.Add(900, AdSpotWorkerHarness.MakeMediaRow(900, eligible: false), harness.AdsLibraryId);

            // When the operator retires it after the repair read but before the repair flip...
            harness.CatalogWriter.BeforeSetEligible = RetireSpotOnFlipOn(harness, 1);
            await Tick(harness);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheRepairFlipOnHappened() => Assert.Contains((900L, true), harness.CatalogWriter.SetEligibleHistory);

        [Fact]
        public void TheRowEndsSwitchedOff() =>
            Assert.Equal((900L, false), harness.CatalogWriter.SetEligibleHistory.Last(h => h.MediaId == 900));
    }
}
