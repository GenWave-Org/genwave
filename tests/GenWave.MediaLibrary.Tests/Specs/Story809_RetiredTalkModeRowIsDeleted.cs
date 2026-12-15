// T809 follow-up (Dean 12-15) — db/56 deletes the orphan TalkRules:Mode settings row and nothing else.
// BDD specification — xUnit, Postgres-backed (Category=Integration) via DatabaseCollection.
using Dapper;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureRetiredTalkModeRowIsDeleted
{
    private const string Script = "56-retired-talk-mode-migration.sh";

    private static async Task SeedAsync(DatabaseFixture db, string key, string jsonValue)
    {
        await using var conn = await db.StationDataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "insert into station.settings (key, value) values (@key, @jsonValue::jsonb) " +
            "on conflict (key) do update set value = excluded.value",
            new { key, jsonValue });
    }

    private static async Task<string[]> KeysAsync(DatabaseFixture db, params string[] keys)
    {
        await using var conn = await db.StationDataSource.OpenConnectionAsync();
        return (await conn.QueryAsync<string>(
            "select key from station.settings where key = any(@keys) order by key", new { keys })).ToArray();
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAStationThatSavedTheRetiredMode(DatabaseFixture db)
    {
        // Given a station that saved TalkRules:Mode and another setting, When db/56 runs twice.
        [Fact]
        public async Task OnlyTheRetiredRowIsGone()
        {
            await db.ResetAsync();
            await SeedAsync(db, "TalkRules:Mode", "\"shadow\"");
            await SeedAsync(db, "TalkRules:CheckRetentionDays", "28");

            db.RunFileInContainer(Path.Combine(db.RepoRoot, "db", Script));
            db.RunFileInContainer(Path.Combine(db.RepoRoot, "db", Script));

            Assert.Equal(
                ["TalkRules:CheckRetentionDays"],
                await KeysAsync(db, "TalkRules:Mode", "TalkRules:CheckRetentionDays"));
        }
    }
}
