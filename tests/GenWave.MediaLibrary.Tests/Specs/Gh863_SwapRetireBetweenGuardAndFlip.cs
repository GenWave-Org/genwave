// gh-#863 — the swap's best-effort flip-on reads "still ready on the new media" and then flips. An
// operator retire landing between the two must not leave the new row airable: the store re-reads
// after the flip and switches the row back off. The retire runs inside the catalog writer's
// BeforeSetEligible hook, i.e. after the guard passed, against live Postgres.

namespace GenWave.MediaLibrary.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.MediaLibrary.Station;
using GenWave.MediaLibrary.Tests.Fakes;

public static class Gh863FeatureASwapRetiredMidFlipEndsOff
{
    const int CurrentVersion = 70_000;

    static Task<long> SeedAuthoredMediaAsync(DatabaseFixture db, bool eligible) =>
        Harness.Repo(db).InsertAuthoredAsync(
            Harness.AuthoredInsert(path: $"/authored/gh863-{Guid.NewGuid():N}.wav", eligible: eligible),
            CancellationToken.None);

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioARetireLandsBetweenTheGuardAndTheFlipOn(DatabaseFixture db) : IAsyncLifetime
    {
        readonly FakeAuthoredCatalogWriter catalogWriter = new(Harness.Repo(db));
        long newMediaId;
        bool swapped;

        public async Task InitializeAsync()
        {
            // Given a ready spot re-rendered onto a fresh, still-ineligible row...
            await db.ResetAsync();
            await db.ResetAdsAndShowsAsync();
            var repo = Harness.AdSpotRepoWithCatalogWriter(db, catalogWriter);
            var oldMediaId = await SeedAuthoredMediaAsync(db, eligible: true);
            newMediaId = await SeedAuthoredMediaAsync(db, eligible: false);
            var sponsorId = await Harness.SeedSponsorAsync(db, "Bramble & Fitch");
            var id = await Harness.SeedReadySpotAsync(repo, sponsorId, mediaId: oldMediaId, renderVersion: 0);

            // ...and the operator retires it after the swap's guard but before the new row's flip-on...
            var done = false;
            catalogWriter.BeforeSetEligible = async (mediaId, eligible) =>
            {
                if (done || !eligible || mediaId != newMediaId) return;
                done = true;
                var current = await repo.GetByIdAsync(id, CancellationToken.None)
                    ?? throw new InvalidOperationException("arrange: spot vanished");
                var retired = await repo.RetireAsync(id, current.Version, CancellationToken.None);
                if (retired.Result != AdSpotWriteResult.Updated)
                    throw new InvalidOperationException("arrange: retiring the spot did not apply");
            };

            // When the swap runs...
            swapped = await repo.SwapRenderedMediaAsync(
                id, oldMediaId, newMediaId, renderVersion: CurrentVersion, appVersion: "v9.9.9", CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheSwapCommitted() => Assert.True(swapped);

        [Fact]
        public void TheFlipOnRan() => Assert.Contains((newMediaId, true), catalogWriter.Calls);

        [Fact]
        public async Task TheNewRowEndsIneligible() => Assert.False(await Harness.EligibleOfAsync(db, newMediaId));
    }
}
