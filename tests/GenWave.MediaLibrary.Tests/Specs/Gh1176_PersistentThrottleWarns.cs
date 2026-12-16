// gh-#1176 — A MusicBrainz that only ever answers "slow down" is reported, not left quiet.
// BDD specification — xUnit, Postgres-backed (Category=Integration) via DatabaseCollection; the lookup is a fake IYearLookup.
using GenWave.MediaLibrary.Catalog;
using GenWave.MediaLibrary.Enrich;
using GenWave.MediaLibrary.Tests.Fakes;
using GenWave.MediaLibrary.Options;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeaturePersistentThrottleWarns
{
    const int Threshold = 10;   // the promised literal; ThePromisedThresholdIsTen pins the production constant to it
    const string BlockedText = "lookup has been throttled for";

    static async Task SeedAsync(MediaRepository repo, int? year)
    {
        var id = await repo.InsertDiscoveredAsync($"/synthetic/{Guid.NewGuid():N}.flac", "flac", 100, Harness.Mtime, CancellationToken.None);
        await repo.WriteEnrichmentAsync(
            id, Harness.ReadyResultWith(artist: "Artist", title: "Song") with { Year = year }, CancellationToken.None);
    }

    static EnrichmentService Service(
        MediaRepository repo, FakeYearLookup fake, CapturingLogger<EnrichmentService> logger,
        FakeOptionsMonitor<YearLookupOptions>? yearOptions = null) =>
        new(repo,
            new Enricher(new FakeLoudnessAnalyzer()),
            System.Threading.Channels.Channel.CreateUnbounded<long>(),
            new FakeOptionsMonitor<LibraryOptions>(new LibraryOptions()),
            logger,
            new FakeCueAnalyzer(),
            Microsoft.Extensions.Options.Options.Create(new GenWave.Loudness.CueDetectionOptions()),
            new FakeEnergyAnalyzer(),
            new FakeBpmAnalyzer(),
            fake,
            yearOptions ?? new FakeOptionsMonitor<YearLookupOptions>(new YearLookupOptions()));

    static FakeYearLookup AlwaysThrottled()
    {
        var fake = new FakeYearLookup();
        fake.SetFallback(null, throttled: true);
        return fake;
    }

    static async Task RoundsAsync(Func<CancellationToken, Task> pass, int rounds)
    {
        for (var i = 0; i < rounds; i++)
            await pass(CancellationToken.None);
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioThrottleOnlyRoundsPileUp(DatabaseFixture db)
    {
        [Fact]
        public void ThePromisedThresholdIsTen() =>
            Assert.Equal(10, EnrichmentService.ThrottleOnlyRoundsBeforeWarning);

        [Fact]
        public async Task NineThrottleOnlyRoundsStayQuiet()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, AlwaysThrottled(), logger);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);

            Assert.Empty(logger.Warnings);
            Assert.Equal(Threshold - 1, logger.Informational.Count(m => m.Contains("asked us to slow down")));
        }

        [Fact]
        public async Task TheTenthThrottleOnlyRoundWarnsInsteadOfTheSlowDownLine()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, AlwaysThrottled(), logger);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold);

            var warning = Assert.Single(logger.Warnings);
            Assert.Equal(
                $"MusicBrainz year lookup has been throttled for {Threshold} rounds in a row with nothing looked up; it may be blocking this station",
                warning);
            Assert.Equal(Threshold - 1, logger.Informational.Count(m => m.Contains("asked us to slow down")));
        }

        [Fact]
        public async Task AnAnsweredRoundResetsTheCount()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            var fake = AlwaysThrottled();
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, fake, logger);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);
            await SeedAsync(repo, year: null);
            fake.Enqueue(1999);   // one row of the next round gets an answer, the rest are still throttled
            await svc.BackfillYearLookupAsync(CancellationToken.None);
            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);

            Assert.DoesNotContain(logger.Warnings, m => m.Contains(BlockedText));
        }

        [Fact]
        public async Task ARealFailureResetsTheCount()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            var fake = AlwaysThrottled();
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, fake, logger);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);
            fake.Enqueue(null, failed: true);
            await svc.BackfillYearLookupAsync(CancellationToken.None);
            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);

            Assert.DoesNotContain(logger.Warnings, m => m.Contains(BlockedText));
            Assert.Single(logger.Warnings, m => m.Contains("appears unreachable"));
        }

        [Fact]
        public async Task ARoundWithTheKillSwitchOffLeavesTheCountUnchanged()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            var options = new FakeOptionsMonitor<YearLookupOptions>(new YearLookupOptions());
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, AlwaysThrottled(), logger, options);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);
            options.CurrentValue = new YearLookupOptions { Enabled = false };
            await svc.BackfillYearLookupAsync(CancellationToken.None);
            options.CurrentValue = new YearLookupOptions();
            await svc.BackfillYearLookupAsync(CancellationToken.None);

            Assert.Single(logger.Warnings, m => m.Contains(BlockedText));
        }

        [Fact]
        public async Task AnEmptyBatchLeavesTheCountUnchanged()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, AlwaysThrottled(), logger);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);
            await db.ResetAsync();   // nothing left to claim: an empty batch
            await svc.BackfillYearLookupAsync(CancellationToken.None);
            await SeedAsync(repo, year: null);
            await svc.BackfillYearLookupAsync(CancellationToken.None);

            Assert.Single(logger.Warnings, m => m.Contains(BlockedText));
        }

        [Fact]
        public async Task TheWarningRepeatsEveryRoundUntilALookupAnswers()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            var fake = AlwaysThrottled();
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, fake, logger);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold + 2);
            Assert.Equal(3, logger.Warnings.Count(m => m.Contains(BlockedText)));

            fake.Enqueue(1999);
            await svc.BackfillYearLookupAsync(CancellationToken.None);   // answered: back to quiet
            await SeedAsync(repo, year: null);
            await svc.BackfillYearLookupAsync(CancellationToken.None);

            Assert.Equal(3, logger.Warnings.Count(m => m.Contains(BlockedText)));
        }
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioThePassesCountSeparately(DatabaseFixture db)
    {
        [Fact]
        public async Task YearPassRoundsDoNotMakeTheOriginalYearPassWarn()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);   // claimed by the year pass
            await SeedAsync(repo, year: 2008);   // claimed by the original-year pass
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, AlwaysThrottled(), logger);

            await RoundsAsync(svc.BackfillYearLookupAsync, Threshold - 1);
            await RoundsAsync(svc.BackfillOriginalYearAsync, 1);
            Assert.Empty(logger.Warnings);

            await RoundsAsync(svc.BackfillYearLookupAsync, 1);
            Assert.Single(logger.Warnings, m => m.Contains("year lookup has been throttled") && !m.Contains("original"));
        }

        [Fact]
        public async Task OriginalYearPassRoundsDoNotMakeTheYearPassWarn()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, year: null);
            await SeedAsync(repo, year: 2008);
            var logger = new CapturingLogger<EnrichmentService>();
            var svc = Service(repo, AlwaysThrottled(), logger);

            await RoundsAsync(svc.BackfillOriginalYearAsync, Threshold - 1);
            await RoundsAsync(svc.BackfillYearLookupAsync, 1);
            Assert.Empty(logger.Warnings);

            await RoundsAsync(svc.BackfillOriginalYearAsync, 1);
            Assert.Single(logger.Warnings, m => m.Contains("original year lookup has been throttled"));
        }
    }
}
