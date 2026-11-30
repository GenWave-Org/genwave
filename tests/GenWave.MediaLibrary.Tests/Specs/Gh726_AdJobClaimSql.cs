// gh-#726 — AdSpotRepository's half: the job claim checks the spot's state in the SAME update, and
// ReleaseOrphanedJobsAsync frees every claim except live ones, as failed. REAL Postgres via
// DatabaseFixture — the Gh865_AutoRerenderMarkerStore.cs idiom.

using Dapper;
using GenWave.Core.Domain;
using GenWave.MediaLibrary.Station;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class Gh726FeatureAdJobClaimSql
{
    static readonly AdState[] DraftOnly = [AdState.Draft];

    static async Task<(AdSpotRepository Repo, long Id)> SeedAsync(DatabaseFixture db, AdState state)
    {
        await db.ResetAsync();
        await db.ResetAdsAndShowsAsync();
        var repo = Harness.AdSpotRepo(db);
        var sponsorId = await Harness.SeedSponsorAsync(db, "Bramble & Fitch");
        var created = await repo.CreateAsync(
            new NewAdSpot(sponsorId, "Spot", Brief: "A brief", Script: null, AdSource.Owner,
                PackSlug: null, SpotSeconds: 30, VoicePlan: null, BedMediaId: null,
                InitialState: AdState.Draft, FailReason: null),
            CancellationToken.None);
        await using (var conn = await db.StationDataSource.OpenConnectionAsync())
            await conn.ExecuteAsync(
                "update station.ad_spot set state = @state::station.ad_state where id = @id",
                new { id = created.Id, state = state.ToString().ToLowerInvariant() });
        return (repo, created.Id);
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAClaimOnASpotOutsideTheAllowedStates(DatabaseFixture db) : IAsyncLifetime
    {
        AdSpotJobStampOutcome outcome;
        AdSpot? spot;

        public async Task InitializeAsync()
        {
            var (repo, id) = await SeedAsync(db, AdState.Approved);
            outcome = await repo.StampJobAsync(id, "write", DraftOnly, CancellationToken.None);
            spot = await repo.GetByIdAsync(id, CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ReportsWrongState() => Assert.Equal(AdSpotJobStampResult.WrongState, outcome.Result);

        [Fact]
        public void StampsNothing() => Assert.Null(spot?.JobKind);
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAClaimInsideTheAllowedStates(DatabaseFixture db) : IAsyncLifetime
    {
        AdSpotJobStampOutcome first;
        AdSpotJobStampOutcome second;
        AdSpotJobStampOutcome missing;
        AdSpotJobStampOutcome anyState;

        public async Task InitializeAsync()
        {
            var (repo, id) = await SeedAsync(db, AdState.Draft);
            first = await repo.StampJobAsync(id, "write", DraftOnly, CancellationToken.None);
            second = await repo.StampJobAsync(id, "write", DraftOnly, CancellationToken.None);
            missing = await repo.StampJobAsync(id + 1000, "write", DraftOnly, CancellationToken.None);

            var sponsorId = (await repo.GetByIdAsync(id, CancellationToken.None))!.SponsorId;
            var approved = await repo.CreateAsync(
                new NewAdSpot(sponsorId, "Approved", Brief: "A brief", Script: null, AdSource.Owner,
                    PackSlug: null, SpotSeconds: 30, VoicePlan: null, BedMediaId: null,
                    InitialState: AdState.Approved, FailReason: null),
                CancellationToken.None);
            anyState = await repo.StampJobAsync(approved.Id, "preview", null, CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void IsStamped() => Assert.Equal(AdSpotJobStampResult.Stamped, first.Result);

        [Fact]
        public void ASecondClaimIsStillBusy() => Assert.Equal(AdSpotJobStampResult.Busy, second.Result);

        [Fact]
        public void AnUnknownIdIsStillNotFound() => Assert.Equal(AdSpotJobStampResult.NotFound, missing.Result);

        [Fact]
        public void NoStateListAllowsAnyState() => Assert.Equal(AdSpotJobStampResult.Stamped, anyState.Result);
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioReleasingOrphanedClaims(DatabaseFixture db) : IAsyncLifetime
    {
        int released;
        AdSpot? orphan;
        AdSpot? live;

        public async Task InitializeAsync()
        {
            var (repo, orphanId) = await SeedAsync(db, AdState.Draft);
            var sponsorId = (await repo.GetByIdAsync(orphanId, CancellationToken.None))!.SponsorId;
            var liveSpot = await repo.CreateAsync(
                new NewAdSpot(sponsorId, "Live", Brief: "A brief", Script: null, AdSource.Owner,
                    PackSlug: null, SpotSeconds: 30, VoicePlan: null, BedMediaId: null,
                    InitialState: AdState.Draft, FailReason: null),
                CancellationToken.None);
            await repo.StampJobAsync(orphanId, "preview", null, CancellationToken.None);
            await repo.StampJobAsync(liveSpot.Id, "write", null, CancellationToken.None);

            released = await repo.ReleaseOrphanedJobsAsync([liveSpot.Id], "restarted", CancellationToken.None);
            orphan = await repo.GetByIdAsync(orphanId, CancellationToken.None);
            live = await repo.GetByIdAsync(liveSpot.Id, CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void OnlyTheOrphanIsCounted() => Assert.Equal(1, released);

        [Fact]
        public void TheOrphanIsReleased() => Assert.Null(orphan?.JobKind);

        [Fact]
        public void TheOrphanCarriesTheError() => Assert.Equal("restarted", orphan?.JobError);

        [Fact]
        public void TheOrphanNamesTheKindThatFailed() => Assert.Equal("preview", orphan?.JobFailedKind);

        [Fact]
        public void TheLiveClaimIsKept() => Assert.Equal("write", live?.JobKind);
    }
}
