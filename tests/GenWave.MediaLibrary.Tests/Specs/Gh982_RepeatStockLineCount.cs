// gh-#982 — the LLM tile's "stock lines from repeats" count reads station.booth_log
// gh-#1085 — and, with the talk rules on, station.talk_check
//
// Postgres-backed (Category=Integration, shared DatabaseFixture): the kind, outcome and time filters are SQL.
// Rows are written through BoothLogWriter's own summary, so the count can't drift from what the writer writes.

using Dapper;
using GenWave.Core.Events;
using GenWave.MediaLibrary.Station;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureRepeatStockLineCount
{
    static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    static async Task InsertAsync(DatabaseFixture db, string kind, string summary, DateTimeOffset occurredAt)
    {
        await using var conn = await db.StationDataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "insert into station.booth_log (occurred_at, kind, summary) values (@occurredAt, @kind, @summary)",
            new { occurredAt, kind, summary });
    }

    static async Task ResetAsync(DatabaseFixture db)
    {
        await db.ResetBoothLogAsync();
        await using var conn = await db.StationDataSource.OpenConnectionAsync();
        await conn.ExecuteAsync("truncate table station.talk_check");
    }

    static string SummaryOf(RepeatOutcome outcome) =>
        BoothLogWriter.Summarize(new RepeatCaught(1, "in three two one", outcome));

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioRepeatRowsOfSeveralOutcomesAndAges(DatabaseFixture db)
    {
        [Fact]
        public async Task OnlyTemplateOutcomesInsideTheHourAreCounted()
        {
            await ResetAsync(db);
            await InsertAsync(db, "repeat-caught", SummaryOf(RepeatOutcome.Template), Now.AddMinutes(-5));
            await InsertAsync(db, "repeat-caught", SummaryOf(RepeatOutcome.Template), Now.AddMinutes(-59));
            await InsertAsync(db, "repeat-caught", SummaryOf(RepeatOutcome.Template), Now.AddMinutes(-61));
            await InsertAsync(db, "repeat-caught", SummaryOf(RepeatOutcome.Trimmed), Now.AddMinutes(-5));
            await InsertAsync(db, "repeat-caught", SummaryOf(RepeatOutcome.ReAsked), Now.AddMinutes(-5));
            await InsertAsync(db, "repeat-caught", SummaryOf(RepeatOutcome.Dropped), Now.AddMinutes(-5));
            await InsertAsync(db, "patter", "Repeat caught: \"x\" — template", Now.AddMinutes(-5));
            var counter = new RepeatStockLineRepository(
                new Lazy<NpgsqlDataSource>(() => db.StationDataSource), NullLogger<RepeatStockLineRepository>.Instance);

            Assert.Equal(2, await counter.CountSinceAsync(Now.AddHours(-1), CancellationToken.None));
        }
    }

    static async Task InsertCheckAsync(DatabaseFixture db, string mode, string outcome, string verdicts, DateTimeOffset checkedAt)
    {
        await using var conn = await db.StationDataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            """
            insert into station.talk_check (checked_at, talk_kind, attempt, mode, raw_reply, snapshot, verdicts, outcome)
            values (@checkedAt, 'dj-line', 2, @mode, 'hi', '{}'::jsonb, @verdicts::jsonb, @outcome)
            """,
            new { checkedAt, mode, verdicts, outcome });
    }

    static string Flagged(string ruleId, string reason = "Said before") =>
        "{\"" + ruleId + "\": {\"on\": true, \"flag\": {\"reason\": \"" + reason + "\", \"ask\": \"Say it fresh\", \"evidence\": \"in three two one\"}}}";

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheTalkRulesAreOn(DatabaseFixture db)
    {
        [Fact]
        public async Task RulesModeRepeatTemplatesCountOncePerLineAlongsideLegacyRows()
        {
            await ResetAsync(db);

            // Counted: one legacy row, a repeat-phrases template, a catchphrase-limits template, and one line both flagged.
            await InsertAsync(db, "repeat-caught", SummaryOf(RepeatOutcome.Template), Now.AddMinutes(-5));
            await InsertCheckAsync(db, "rules", "template", Flagged("repeat-phrases"), Now.AddMinutes(-5));
            await InsertCheckAsync(db, "rules", "template", Flagged("catchphrase-limits"), Now.AddMinutes(-5));
            await InsertCheckAsync(
                db, "rules", "template",
                """{"repeat-phrases": {"on": true, "flag": {"reason": "a"}}, "catchphrase-limits": {"on": true, "flag": {"reason": "b"}}}""",
                Now.AddMinutes(-5));

            // Not counted: re-asked, dropped, shadow mode, another rule, a rule switched off, a judge that could not run, too old.
            await InsertCheckAsync(db, "rules", "re-asked", Flagged("repeat-phrases"), Now.AddMinutes(-5));
            await InsertCheckAsync(db, "rules", "dropped", Flagged("repeat-phrases"), Now.AddMinutes(-5));
            await InsertCheckAsync(db, "shadow", "template", Flagged("repeat-phrases"), Now.AddMinutes(-5));
            await InsertCheckAsync(db, "rules", "template", Flagged("clean-language"), Now.AddMinutes(-5));
            await InsertCheckAsync(
                db, "rules", "template", """{"repeat-phrases": {"on": false, "flag": {"reason": "a"}}}""", Now.AddMinutes(-5));
            await InsertCheckAsync(db, "rules", "template", Flagged("repeat-phrases", "Could not check"), Now.AddMinutes(-5));
            await InsertCheckAsync(db, "rules", "template", """{"repeat-phrases": {"on": true, "flag": null}}""", Now.AddMinutes(-5));
            await InsertCheckAsync(db, "rules", "template", Flagged("repeat-phrases"), Now.AddMinutes(-61));
            var counter = new RepeatStockLineRepository(
                new Lazy<NpgsqlDataSource>(() => db.StationDataSource), NullLogger<RepeatStockLineRepository>.Instance);

            Assert.Equal(4, await counter.CountSinceAsync(Now.AddHours(-1), CancellationToken.None));
        }
    }
}
