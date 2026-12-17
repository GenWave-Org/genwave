// STORY-575 AC1–AC5 — The opener history reader over station.utterance (SPEC F220.33 · PLAN T811)
//
// BDD specification — xUnit. Postgres-backed (Category=Integration, shared DatabaseFixture); T811 activated every fact.

using Dapper;
using GenWave.Core.TalkRules;
using GenWave.MediaLibrary.Station;
using Microsoft.Extensions.Logging.Abstractions;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureOpenerHistoryReader
{
    const string ShiftKey = "1|Monday|360|2026-12-07";

    static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    sealed record Line(string Text, TimeSpan Ago, bool Fallback = false, string Key = ShiftKey);

    static IEnumerable<Line> Many(int count, string text, TimeSpan ago, bool fallback = false, string key = ShiftKey) =>
        Enumerable.Range(0, count).Select(i => new Line($"{text} number {i}", ago, fallback, key));

    static async Task<int> SeedAsync(DatabaseFixture db, IEnumerable<Line> lines, IEnumerable<Line>? anotherDjsLines = null)
    {
        await db.ResetStationAsync();
        await using var conn = await db.StationDataSource.OpenConnectionAsync();
        var persona = await conn.QuerySingleAsync<int>("insert into station.persona (name) values ('Flip') returning id");
        await InsertAsync(conn, persona, lines);
        if (anotherDjsLines is not null)
        {
            var another = await conn.QuerySingleAsync<int>("insert into station.persona (name) values ('Tony') returning id");
            await InsertAsync(conn, another, anotherDjsLines);
        }

        return persona;
    }

    static async Task InsertAsync(Npgsql.NpgsqlConnection conn, int persona, IEnumerable<Line> lines)
    {
        foreach (var line in lines)
        {
            await conn.ExecuteAsync(
                """
                insert into station.utterance (persona_id, kind, segment_kind, shift_key, text, fallback, written_at)
                values (@persona, 'patter', 'LeadIn', @key, @text, @fallback, @writtenAt)
                """,
                new { persona, key = line.Key, text = line.Text, fallback = line.Fallback, writtenAt = Now - line.Ago });
        }
    }

    // The port reads the two halves apart (the writer caches the usual one); the facts judge them together.
    static async Task<TalkOpeners?> ReadAsync(DatabaseFixture db, int persona, string? shiftKey, DateTimeOffset? at = null)
    {
        var history = new OpenerHistoryRepository(
            new Lazy<Npgsql.NpgsqlDataSource>(() => db.StationDataSource), NullLogger<OpenerHistoryRepository>.Instance);
        var usual = await history.ReadUsualAsync(persona, shiftKey, at ?? Now, CancellationToken.None);
        var recent = await history.ReadRecentAsync(persona, shiftKey, at ?? Now, CancellationToken.None);
        return usual is null || recent is null ? null : new TalkOpeners(usual.Usual, recent, usual.TooFewLines);
    }

    // AC1 — 100 lines in the 7 days before the shift: 60 "oh gang", 4 "hey there"
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioUsualOpeners(DatabaseFixture db)
    {
        [Fact]
        public async Task OnlyTheOpenerAtOrOverTheUsualShareIsUsual()
        {
            var before = TimeSpan.FromDays(2);
            var lines = Many(60, "Oh, gang", before, key: "old")
                .Concat(Many(4, "Hey there", before, key: "old"))
                .Concat(Enumerable.Range(0, 36).Select(i => new Line($"Unique{i} opener{i} here", before, Key: "old")))
                .Append(new Line("Starting the shift now", TimeSpan.FromHours(1)));
            var persona = await SeedAsync(db, lines);

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.False(openers.TooFewLines);
            Assert.Equal(["oh gang"], openers.Usual);
        }
    }

    // AC1 (boundary) — an opener is usual from 10% of the week's lines; 5% let a 5.4% opener pass as a signature
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioUsualShareBoundary(DatabaseFixture db)
    {
        static IEnumerable<Line> Week(int ohGang, int total) =>
            Many(ohGang, "Oh gang", TimeSpan.FromDays(2), key: "old")
                .Concat(Enumerable.Range(0, total - ohGang).Select(i => new Line($"Unique{i} opener{i} here", TimeSpan.FromDays(2), Key: "old")));

        [Fact]
        public async Task AnOpenerAtExactlyTenPercentIsUsual()
        {
            var persona = await SeedAsync(db, Week(ohGang: 10, total: 100));

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.Equal(["oh gang"], openers.Usual);
        }

        [Fact]
        public async Task AnOpenerJustUnderTenPercentIsNotUsual()
        {
            var persona = await SeedAsync(db, Week(ohGang: 9, total: 100));

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.Empty(openers.Usual);
        }

        [Fact]
        public async Task AnOpenerAtFivePointFourPercentIsNotUsual()
        {
            var persona = await SeedAsync(db, Week(ohGang: 7, total: 130));

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.Empty(openers.Usual);
        }
    }

    // AC1 (another DJ) — a second persona's prior-week lines neither make an opener usual nor count toward the minimum
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAnotherDjsWeek(DatabaseFixture db)
    {
        [Fact]
        public async Task TheirOpenerIsNotUsualForThisDj()
        {
            var own = Many(25, "Oh gang", TimeSpan.FromDays(2), key: "old");
            var another = Many(10, "Ah 2026 is", TimeSpan.FromDays(2), key: "old");
            var persona = await SeedAsync(db, own, another);

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.False(openers.TooFewLines);
            Assert.DoesNotContain("ah 2026", openers.Usual);
            Assert.Equal(["oh gang"], openers.Usual);
        }

        [Fact]
        public async Task TheirLinesDoNotCountTowardTheTwentyLineMinimum()
        {
            var own = Many(10, "Oh gang", TimeSpan.FromDays(2), key: "old");
            var another = Many(15, "Ah 2026 is", TimeSpan.FromDays(2), key: "old");
            var persona = await SeedAsync(db, own, another);

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.True(openers.TooFewLines);
            Assert.Empty(openers.Usual);
        }
    }

    // AC2 — 30 "ah 2026" lines, all inside the current shift
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioBeforeTheShiftOnly(DatabaseFixture db)
    {
        [Fact]
        public async Task ItIsNotAUsualOpener()
        {
            var lines = Many(25, "Oh gang", TimeSpan.FromDays(2), key: "old")
                .Concat(Many(30, "Ah 2026 is", TimeSpan.FromMinutes(30)));
            var persona = await SeedAsync(db, lines);

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.DoesNotContain("ah 2026", openers.Usual);
            Assert.Equal(["oh gang"], openers.Usual);
        }
    }

    // AC3 — fewer than 20 lines in the window
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTooFewLines(DatabaseFixture db)
    {
        [Fact]
        public async Task TheHistorySaysTooFew()
        {
            var persona = await SeedAsync(db, Many(19, "Oh gang", TimeSpan.FromDays(2), key: "old"));

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.True(openers.TooFewLines);
            Assert.Empty(openers.Usual);
        }
    }

    // AC4 — six accepted lines this shift
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioRecentOpeners(DatabaseFixture db)
    {
        static IEnumerable<Line> SixThisShift() =>
            new[] { "alpha one x", "bravo two x", "charlie three x", "delta four x", "echo five x", "foxtrot six x" }
                .Select((text, i) => new Line(text, TimeSpan.FromMinutes(60 - i * 10)));

        [Fact]
        public async Task TheLastFourAreReturnedNewestFirst()
        {
            var persona = await SeedAsync(db, SixThisShift());

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.Equal(["foxtrot six", "echo five", "delta four", "charlie three"], openers.Recent);
        }

        [Fact]
        public async Task LinesFromAnotherShiftAreLeftOut()
        {
            var lines = SixThisShift().Append(
                new Line("Zulu other shift", TimeSpan.FromMinutes(2), Key: "1|Monday|360|2026-11-30"));
            var persona = await SeedAsync(db, lines);

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.DoesNotContain("zulu other", openers.Recent);
            Assert.Equal(["foxtrot six", "echo five", "delta four", "charlie three"], openers.Recent);
        }

        [Fact]
        public async Task AnotherDjsLinesInTheSameShiftAreLeftOut()
        {
            var another = new[] { new Line("Zulu another dj", TimeSpan.FromMinutes(2)), new Line("Yankee another dj", TimeSpan.FromMinutes(1)) };
            var persona = await SeedAsync(db, SixThisShift(), another);

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.DoesNotContain("zulu another", openers.Recent);
            Assert.DoesNotContain("yankee another", openers.Recent);
            Assert.Equal(["foxtrot six", "echo five", "delta four", "charlie three"], openers.Recent);
        }

        [Fact]
        public async Task TemplateFallbackLinesAreLeftOut()
        {
            var lines = SixThisShift().Append(new Line("Template line here", TimeSpan.FromMinutes(1), Fallback: true));
            var persona = await SeedAsync(db, lines);

            var openers = await ReadAsync(db, persona, ShiftKey);

            Assert.NotNull(openers);
            Assert.Equal(["foxtrot six", "echo five", "delta four", "charlie three"], openers.Recent);
        }
    }

    // A station clock carries a UTC-6 offset; Npgsql rejects that as a timestamptz parameter unless normalised
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioNonUtcClock(DatabaseFixture db)
    {
        [Fact]
        public async Task TheResultMatchesTheUtcRead()
        {
            var lines = Many(25, "Oh gang", TimeSpan.FromDays(2), key: "old")
                .Concat(Many(3, "This shift line", TimeSpan.FromMinutes(30)));
            var persona = await SeedAsync(db, lines);

            var utc = await ReadAsync(db, persona, ShiftKey);
            var local = await ReadAsync(db, persona, ShiftKey, Now.ToOffset(TimeSpan.FromHours(-6)));

            Assert.NotNull(utc);
            Assert.NotNull(local);
            Assert.Equal(utc.Usual, local.Usual);
            Assert.Equal(utc.Recent, local.Recent);
            Assert.Equal(["oh gang"], local.Usual);
        }
    }

    // AC5 — a break with no shift
    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioNoShift(DatabaseFixture db)
    {
        [Fact]
        public async Task TheRecentOpenersComeFromTheLastSixtyMinutes()
        {
            var lines = new[]
            {
                new Line("Ancient lines here", TimeSpan.FromMinutes(90), Key: "x"),
                new Line("Older line here", TimeSpan.FromMinutes(50), Key: "y"),
                new Line("Newer line here", TimeSpan.FromMinutes(10), Key: "z"),
            };
            var persona = await SeedAsync(db, lines);

            var openers = await ReadAsync(db, persona, null);

            Assert.NotNull(openers);
            Assert.Equal(["newer line", "older line"], openers.Recent);
        }
    }
}
