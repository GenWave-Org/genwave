// gh-#1172 — The original release year is looked up from MusicBrainz and stored beside the catalog year.
// BDD specification — xUnit, Postgres-backed (Category=Integration) via DatabaseCollection; the lookup is a fake IYearLookup.
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using GenWave.Core.TalkRules;
using GenWave.MediaLibrary.Station;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.MediaLibrary.Catalog;
using GenWave.MediaLibrary.Options;
using GenWave.MediaLibrary.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureOriginalYearIsLookedUp
{
    private const string Script = "57-original-year-migration.sh";

    sealed class OriginalYearRow
    {
        public int? OriginalYear { get; set; }
        public DateTime? OriginalYearLookupAt { get; set; }
    }

    static async Task<OriginalYearRow> RowAsync(DatabaseFixture db, long id)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        return await conn.QuerySingleAsync<OriginalYearRow>(
            "select original_year as OriginalYear, original_year_lookup_at as OriginalYearLookupAt from library.media where id = @id", new { id });
    }

    static async Task<long> SeedAsync(MediaRepository repo, string artist, string title, int? year = 2008)
    {
        var id = await repo.InsertDiscoveredAsync($"/synthetic/{Guid.NewGuid():N}.flac", "flac", 100, Harness.Mtime, CancellationToken.None);
        await repo.WriteEnrichmentAsync(id, Harness.ReadyResultWith(artist: artist, title: title) with { Year = year }, CancellationToken.None);
        return id;
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheMigration(DatabaseFixture db)
    {
        // Given a library table without the columns, When db/57 runs twice
        [Fact]
        public async Task AddsBothColumnsAndRunsTwiceCleanly()
        {
            await db.ResetAsync();
            await using (var conn = await db.DataSource.OpenConnectionAsync())
                await conn.ExecuteAsync("alter table library.media drop column original_year, drop column original_year_lookup_at");

            db.RunFileInContainer(Path.Combine(db.RepoRoot, "db", Script));
            db.RunFileInContainer(Path.Combine(db.RepoRoot, "db", Script));

            await using var check = await db.DataSource.OpenConnectionAsync();
            var columns = (await check.QueryAsync<string>(
                "select column_name from information_schema.columns where table_schema = 'library' and table_name = 'media' " +
                "and column_name in ('original_year', 'original_year_lookup_at') order by column_name")).ToArray();
            Assert.Equal(["original_year", "original_year_lookup_at"], columns);
        }
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheClaims(DatabaseFixture db)
    {
        [Fact]
        public async Task OnlyTaggedReadyRowsWithoutAStampAreClaimed()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var eligible = await SeedAsync(repo, "Led Zeppelin", "Black Dog");
            await SeedAsync(repo, "No Year", "Untagged", year: null);
            var done = await SeedAsync(repo, "Already", "Looked Up");
            await repo.WriteOriginalYearResultAsync(done, null, callFailed: false, CancellationToken.None);
            await SeedAsync(repo, "  ", "Blank Artist");

            var claims = await repo.ListOriginalYearClaimsAsync(50, CancellationToken.None);

            Assert.Equal([eligible], claims.Select(claim => claim.Id).ToArray());
        }
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheWrites(DatabaseFixture db)
    {
        [Fact]
        public async Task AHitStoresTheYearAndStamps()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");

            await repo.WriteOriginalYearResultAsync(id, 1971, callFailed: false, CancellationToken.None);

            var row = await RowAsync(db, id);
            Assert.Equal(1971, row.OriginalYear);
            Assert.NotNull(row.OriginalYearLookupAt);
        }

        [Fact]
        public async Task AMissStampsWithNoYear()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");

            await repo.WriteOriginalYearResultAsync(id, null, callFailed: false, CancellationToken.None);

            var row = await RowAsync(db, id);
            Assert.Null(row.OriginalYear);
            Assert.NotNull(row.OriginalYearLookupAt);
        }

        [Fact]
        public async Task AFailedCallWritesNothingSoTheRowIsClaimedAgain()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");

            await repo.WriteOriginalYearResultAsync(id, null, callFailed: true, CancellationToken.None);

            var row = await RowAsync(db, id);
            Assert.Null(row.OriginalYearLookupAt);
            Assert.Single(await repo.ListOriginalYearClaimsAsync(50, CancellationToken.None));
        }

        [Fact]
        public async Task TheReaderReturnsTheStoredYear()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");
            await repo.WriteOriginalYearResultAsync(id, 1971, callFailed: false, CancellationToken.None);
            var reader = new OriginalYearRepository(db.DataSource);

            Assert.Equal(1971, await reader.ReadOriginalYearAsync(id.ToString(), CancellationToken.None));
            Assert.Null(await reader.ReadOriginalYearAsync("not-a-number", CancellationToken.None));
            Assert.Null(await reader.ReadOriginalYearAsync("999999", CancellationToken.None));
        }
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheProductionWiring(DatabaseFixture db)
    {
        // The reader the host resolves must run as library_svc (station_svc has no grant on library).
        [Fact]
        public async Task TheRegisteredReaderReadsTheStoredYearAsLibrarySvc()
        {
            await db.ResetAsync();
            var id = await SeedAsync(Harness.Repo(db), "Led Zeppelin", "Black Dog");
            await Harness.Repo(db).WriteOriginalYearResultAsync(id, 1971, callFailed: false, CancellationToken.None);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Library"] = db.ConnectionString,
                    ["ConnectionStrings:Station"] = db.StationConnectionString,
                })
                .Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMediaLibrary(config);
            services.AddUtteranceStore(db.StationConnectionString, config);
            await using var provider = services.BuildServiceProvider();

            var reader = provider.GetRequiredService<IOriginalYearReader>();

            Assert.Equal(1971, await reader.ReadOriginalYearAsync(id.ToString(), CancellationToken.None));
        }
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioANewArtistOrTitle(DatabaseFixture db)
    {
        [Fact]
        public async Task ARescanThatChangesTheTitleResetsTheLookup()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");
            await repo.WriteOriginalYearResultAsync(id, 1971, callFailed: false, CancellationToken.None);

            await repo.WriteEnrichmentAsync(id, Harness.ReadyResultWith(artist: "Led Zeppelin", title: "Rock and Roll") with { Year = 2008 }, CancellationToken.None);

            var row = await RowAsync(db, id);
            Assert.Null(row.OriginalYear);
            Assert.Null(row.OriginalYearLookupAt);
        }

        [Fact]
        public async Task ARescanThatChangesNothingKeepsTheLookup()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");
            await repo.WriteOriginalYearResultAsync(id, 1971, callFailed: false, CancellationToken.None);

            await repo.WriteEnrichmentAsync(id, Harness.ReadyResultWith(artist: "Led Zeppelin", title: "Black Dog") with { Year = 2008 }, CancellationToken.None);

            Assert.Equal(1971, (await RowAsync(db, id)).OriginalYear);
        }

        [Fact]
        public async Task ATagEditThatChangesTheArtistResetsTheLookupButAnAlbumEditDoesNot()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");
            await repo.WriteOriginalYearResultAsync(id, 1971, callFailed: false, CancellationToken.None);
            var scope = new LibraryScope([1L]);
            var admin = (IAdminMediaWrite)repo;

            var albumOnly = await admin.UpdateReturningVersionAsync(
                id.ToString(), new MediaPatch(null, null, "IV", null, null, null, null), await XminAsync(id), scope, CancellationToken.None);
            Assert.Equal(MediaWriteResult.Updated, albumOnly.Result);
            Assert.Equal(1971, (await RowAsync(db, id)).OriginalYear);

            var artist = await admin.UpdateReturningVersionAsync(
                id.ToString(), new MediaPatch(null, "Led Zeppelin II", null, null, null, null, null), await XminAsync(id), scope, CancellationToken.None);
            Assert.Equal(MediaWriteResult.Updated, artist.Result);
            var row = await RowAsync(db, id);
            Assert.Null(row.OriginalYear);
            Assert.Null(row.OriginalYearLookupAt);
        }

        private async Task<string> XminAsync(long id)
        {
            await using var conn = await db.DataSource.OpenConnectionAsync();
            return await conn.QuerySingleAsync<string>("select xmin::text from library.media where id = @id", new { id });
        }
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheBackfill(DatabaseFixture db)
    {
        [Fact]
        public async Task AHitIsStoredAndTheSecondPassMakesNoCalls()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var id = await SeedAsync(repo, "Led Zeppelin", "Black Dog");
            var fake = new FakeYearLookup();
            fake.SetFallback(1971);
            var svc = Harness.BackfillYearLookupWith(repo, fake);

            await svc.BackfillOriginalYearAsync(CancellationToken.None);
            await svc.BackfillOriginalYearAsync(CancellationToken.None);

            Assert.Equal(1, fake.Calls);
            Assert.Equal(1971, (await RowAsync(db, id)).OriginalYear);
        }

        [Fact]
        public async Task AFailedCallIsRetriedNextTickAndWarnsOnce()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, "Artist One", "Song One");
            await SeedAsync(repo, "Artist Two", "Song Two");
            var fake = new FakeYearLookup();
            fake.SetFallback(null, failed: true);
            var logger = new CapturingLogger<GenWave.MediaLibrary.Enrich.EnrichmentService>();
            var svc = new GenWave.MediaLibrary.Enrich.EnrichmentService(
                repo, new GenWave.MediaLibrary.Enrich.Enricher(new FakeLoudnessAnalyzer()),
                System.Threading.Channels.Channel.CreateUnbounded<long>(),
                new FakeOptionsMonitor<LibraryOptions>(new LibraryOptions()), logger, new FakeCueAnalyzer(),
                Microsoft.Extensions.Options.Options.Create(new GenWave.Loudness.CueDetectionOptions()),
                new FakeEnergyAnalyzer(), new FakeBpmAnalyzer(), fake,
                new FakeOptionsMonitor<YearLookupOptions>(new YearLookupOptions()));

            await svc.BackfillOriginalYearAsync(CancellationToken.None);
            Assert.Single(logger.Warnings);
            await svc.BackfillOriginalYearAsync(CancellationToken.None);

            Assert.Equal(4, fake.Calls);
        }

        [Fact]
        public async Task TheKillSwitchStopsTheLookup()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            await SeedAsync(repo, "Led Zeppelin", "Black Dog");
            var fake = new FakeYearLookup();
            fake.SetFallback(1971);
            var svc = Harness.BackfillYearLookupWith(
                repo, fake, new FakeOptionsMonitor<YearLookupOptions>(new YearLookupOptions { Enabled = false }));

            await svc.BackfillOriginalYearAsync(CancellationToken.None);

            Assert.Equal(0, fake.Calls);
        }
    }
}
