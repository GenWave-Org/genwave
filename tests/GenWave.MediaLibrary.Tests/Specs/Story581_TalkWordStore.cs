// STORY-581 AC2, AC4 — The change store (SPEC F221.10 · PLAN T826)
//
// BDD specification — xUnit, REAL Postgres via the shared DatabaseFixture (the behaviour under test IS the
// upsert, the cache cleared after it commits, and the migration run again).

using Dapper;
using GenWave.Core.TalkRules;
using GenWave.Host.Tests.Support;
using GenWave.MediaLibrary.Station;
using Npgsql;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureTalkWordStore
{
    const string Db58 = "58-talk-word-migration.sh";

    static TalkWordChangesRepository Repository(DatabaseFixture db) =>
        new(new Lazy<NpgsqlDataSource>(() => db.StationDataSource));

    static async Task ResetAsync(DatabaseFixture db)
    {
        await using var conn = await db.StationDataSource.OpenConnectionAsync();
        await conn.ExecuteAsync("truncate table station.talk_word");
    }

    static T Set<T>(T? value) where T : class => value ?? throw new InvalidOperationException("InitializeAsync did not run.");

    // AC2 — an entry is added
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAnEntryIsAdded(DatabaseFixture db) : IAsyncLifetime
    {
        IReadOnlyDictionary<string, bool>? before;
        IReadOnlyDictionary<string, bool>? after;

        public async Task InitializeAsync()
        {
            await ResetAsync(db);
            var repo = Repository(db);
            before = await repo.GetAllAsync(CancellationToken.None);
            await repo.SetAsync("vibe", true, CancellationToken.None);
            after = await repo.GetAllAsync(CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheNextReadSeesItWithNoRestart() => Assert.True(Set(after)["vibe"]);

        [Fact]
        public void NothingWasStoredBefore() => Assert.Empty(Set(before));
    }

    // A stored change is cleared, so the shipped list decides again
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAChangeIsCleared(DatabaseFixture db) : IAsyncLifetime
    {
        IReadOnlyDictionary<string, bool>? after;

        public async Task InitializeAsync()
        {
            await ResetAsync(db);
            var repo = Repository(db);
            await repo.SetAsync("vibe", false, CancellationToken.None);
            await repo.GetAllAsync(CancellationToken.None);
            await repo.ClearAsync("vibe", CancellationToken.None);
            after = await repo.GetAllAsync(CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheNextReadHasNoRowForIt() => Assert.Empty(Set(after));
    }

    // AC4 — a shipped entry is removed and the migration runs again
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheMigrationRunsAgain(DatabaseFixture db) : IAsyncLifetime
    {
        IReadOnlyDictionary<string, bool>? afterwards;

        public async Task InitializeAsync()
        {
            await ResetAsync(db);
            await Repository(db).SetAsync("vibe", false, CancellationToken.None);

            var script = Path.Combine(db.RepoRoot, "db", Db58);
            db.RunFileInContainer(script);
            db.RunFileInContainer(script);

            afterwards = await Repository(db).GetAllAsync(CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheEntryIsStillRemoved() => Assert.False(Set(afterwards)["vibe"]);
    }

    // the script and its mirror in db/06
    public sealed class ScenarioTheMirror
    {
        [Fact]
        public void TheTextIsEqual()
        {
            var root = RepoRootLocator.Find(AppContext.BaseDirectory);
            var fresh = MirroredSqlBlock.Read(Path.Combine(root, "db", "06-station-settings-migration.sh"), "f221-talk-word");
            var upgrade = MirroredSqlBlock.Read(Path.Combine(root, "db", Db58), "f221-talk-word");

            Assert.Equal(fresh, upgrade);
        }
    }

    // Sad path
    // the write fails
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAFailedWrite(DatabaseFixture db) : IAsyncLifetime
    {
        IReadOnlyDictionary<string, bool>? served;

        public async Task InitializeAsync()
        {
            await ResetAsync(db);
            var repo = Repository(db);
            await repo.GetAllAsync(CancellationToken.None);
            await using (var conn = await db.StationDataSource.OpenConnectionAsync())
            {
                // A change made behind the cache's back: it shows only if the cache is dropped.
                await conn.ExecuteAsync("insert into station.talk_word (entry, listed) values ('vibe', true)");
            }

            // A blank entry, which the table's check refuses.
            await Record.ExceptionAsync(async () => await repo.SetAsync("", true, CancellationToken.None));
            served = await repo.GetAllAsync(CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheCachedListIsUnchanged() => Assert.Empty(Set(served));
    }

    // Sad path — the table refuses an entry that is blank, padded or too long
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAnEntryTheTableRefuses(DatabaseFixture db)
    {
        [Theory]
        [InlineData("")]
        [InlineData(" vibe")]
        [InlineData("vibe ")]
        public async Task ABlankOrPaddedEntryIsRefused(string entry) => await AssertRefusedAsync(entry);

        [Fact]
        public async Task AnEntryOverSixtyCharactersIsRefused() => await AssertRefusedAsync(new string('a', 61));

        [Fact]
        public async Task AnEntryOfSixtyCharactersIsKept()
        {
            await ResetAsync(db);
            var entry = new string('a', 60);
            await Repository(db).SetAsync(entry, true, CancellationToken.None);

            Assert.True((await Repository(db).GetAllAsync(CancellationToken.None))[entry]);
        }

        async Task AssertRefusedAsync(string entry)
        {
            await ResetAsync(db);
            var failure = await Record.ExceptionAsync(async () => await Repository(db).SetAsync(entry, true, CancellationToken.None));

            var refused = Assert.IsType<PostgresException>(failure);
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }
    }
}
