// gh-#767 — one shared "retire and take off the air" path (AdSpotRetirer) for the operator retire
// and AdSpotWorker's refresh-retire, with one logging posture: the flip never fails a retire that
// already committed; a declined or thrown flip logs Warning.

namespace GenWave.Ads.Tests.Specs;

using GenWave.Ads.Tests.Fakes;
using GenWave.Core.Domain;

public static class Gh767FeatureSharedRetirer
{
    sealed class Rig
    {
        public FakeAdSpotLifecycleStore Store { get; } = new();
        public FakeAuthoredCatalogWriter Catalog { get; } = new();
        public CapturingLogger<AdSpotRetirer> Logger { get; } = new();

        public async Task<AdSpotTransitionOutcome> RetireAsync(long id)
        {
            var spot = (await Store.GetByIdAsync(id, CancellationToken.None))!;
            return await new AdSpotRetirer(Store, Catalog, Logger).RetireAsync(id, spot.Version, CancellationToken.None);
        }
    }

    public sealed class ScenarioARenderedSpotIsRetired
    {
        [Fact]
        public async Task ItsMediaIsTakenOffTheAir()
        {
            var rig = new Rig();
            rig.Store.AddSpot(1, AdState.Ready, mediaId: 42);

            var outcome = await rig.RetireAsync(1);

            Assert.Equal(AdSpotWriteResult.Updated, outcome.Result);
            Assert.Equal([(42L, false)], rig.Catalog.SetEligibleHistory);
            Assert.Empty(rig.Logger.Warnings);
        }
    }

    public sealed class ScenarioASpotWithNoAudioIsRetired
    {
        [Fact]
        public async Task NoMediaRowIsTouched()
        {
            var rig = new Rig();
            rig.Store.AddSpot(1, AdState.Draft);

            Assert.Equal(AdSpotWriteResult.Updated, (await rig.RetireAsync(1)).Result);
            Assert.Equal(0, rig.Catalog.SetEligibleCalls);
        }
    }

    public sealed class ScenarioARetireThatDoesNotApply
    {
        [Fact]
        public async Task LeavesTheMediaAlone()
        {
            var rig = new Rig();
            rig.Store.AddSpot(1, AdState.Retired, mediaId: 42);

            Assert.NotEqual(AdSpotWriteResult.Updated, (await rig.RetireAsync(1)).Result);
            Assert.Equal(0, rig.Catalog.SetEligibleCalls);
        }
    }

    public sealed class ScenarioTheFlipFails
    {
        [Fact]
        public async Task ADeclinedFlipStillRetiresAndWarns()
        {
            var rig = new Rig();
            rig.Store.AddSpot(1, AdState.Ready, mediaId: 42);
            rig.Catalog.DeclineOnSetEligible.Add(42);

            Assert.Equal(AdSpotWriteResult.Updated, (await rig.RetireAsync(1)).Result);
            Assert.Contains(rig.Logger.Warnings, w => w.Contains("row not found", StringComparison.Ordinal));
        }

        [Fact]
        public async Task AThrownFlipStillRetiresAndWarns()
        {
            var rig = new Rig();
            rig.Store.AddSpot(1, AdState.Ready, mediaId: 42);
            rig.Catalog.ThrowOnSetEligible.Add(42);

            Assert.Equal(AdSpotWriteResult.Updated, (await rig.RetireAsync(1)).Result);
            Assert.Single(rig.Logger.Warnings);
        }
    }
}
