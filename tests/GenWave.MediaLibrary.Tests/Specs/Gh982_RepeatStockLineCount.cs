// gh-#982 — the LLM tile's "stock lines from repeats" count reads station.booth_log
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

    static string SummaryOf(RepeatOutcome outcome) =>
        BoothLogWriter.Summarize(new RepeatCaught(1, "in three two one", outcome));

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioRepeatRowsOfSeveralOutcomesAndAges(DatabaseFixture db)
    {
        [Fact]
        public async Task OnlyTemplateOutcomesInsideTheHourAreCounted()
        {
            await db.ResetBoothLogAsync();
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
}
