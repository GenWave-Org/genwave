// STORY-576 — A year is only said when it belongs (SPEC F220.32 · PLAN T813)
//
// BDD specification — xUnit. AC11 (the replay against the shadow week) is checked in T814; there is no fact for it here.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureYearsBelong
{
    private static readonly TalkTrack NoYear = new("Song", "Artist", "Album", null, null);

    private static TalkTrack Track(int? year, string title = "Song", string? album = "Album", TalkTrack? crossing = null) =>
        new(title, "Artist", album, year, crossing);

    // The fixture clock reads 2026.
    private static RuleFlag? Judge(string line, TalkTrack? track, TalkList<string>? facts = null, string? owner = null) =>
        new YearsBelongRule().Judge(TalkSnapshots.DjLine(line) with { Track = track, Facts = facts, OwnerMessageCore = owner });

    // AC1 — catalog year 1994, the line says "nineteen seventy-two"
    public sealed class ScenarioAWrongYear
    {
        private readonly RuleFlag? flag = Judge("That one came out in nineteen seventy-two.", Track(1994));

        [Fact]
        public void TheLineIsFlagged() => Assert.NotNull(flag);

        [Fact]
        public void TheAskNamesBothYears()
        {
            Assert.NotNull(flag);
            Assert.Contains("1972", flag.Ask, StringComparison.Ordinal);
            Assert.Contains("1994", flag.Ask, StringComparison.Ordinal);
            Assert.Contains("leave the year out", flag.Ask, StringComparison.Ordinal);
        }

        [Fact]
        public void ADigitYearIsFlaggedToo() => Assert.NotNull(Judge("Back in 1972, it was new.", Track(1994)));

        [Fact]
        public void EveryWrongYearIsNamed()
        {
            var both = Judge("From 1972, or maybe 1980.", Track(1994));
            Assert.NotNull(both);
            Assert.Contains("1972", both.Ask, StringComparison.Ordinal);
            Assert.Contains("1980", both.Ask, StringComparison.Ordinal);
        }
    }

    // AC2 — the catalog year, give or take one
    public sealed class ScenarioTheCatalogYear
    {
        [Theory]
        [InlineData("1994")]
        [InlineData("1993")]
        [InlineData("1995")]
        [InlineData("nineteen ninety-four")]
        public void NoFlag(string year) => Assert.Null(Judge($"From {year}, this one.", Track(1994)));

        [Fact]
        public void TwoYearsOutIsFlagged() => Assert.NotNull(Judge("From 1996, this one.", Track(1994)));
    }

    // AC3 — a year in the title or album
    public sealed class ScenarioAYearInTheTitleOrAlbum
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge("Live at Budokan in 1977.", Track(1994, title: "Live at Budokan 1977")));

        [Fact]
        public void AnAlbumYearIsAllowed() => Assert.Null(Judge("From the 1977 tour.", Track(1994, album: "Tour 1977")));

        [Fact]
        public void ASpelledOutTitleYearIsAllowed() =>
            Assert.Null(Judge("Nineteen seventy-seven, what a year.", Track(1994, title: "Nineteen Seventy Seven")));
    }

    // AC4 — a year from a fact or the owner's message
    public sealed class ScenarioAYearFromAFactOrTheOwner
    {
        [Fact]
        public void NoFlag()
        {
            Assert.Null(Judge("In 1969 it happened.", Track(1994), facts: new TalkList<string>(["The band formed in 1969."])));
            Assert.Null(Judge("In 1969 it happened.", Track(1994), owner: "Play something from 1969."));
        }

        [Fact]
        public void ASpelledOutFactYearIsAllowed() =>
            Assert.Null(Judge("In 1969 it happened.", Track(1994), facts: new TalkList<string>(["Formed in nineteen sixty-nine."])));
    }

    // AC5 — the current local year
    public sealed class ScenarioTheCurrentYear
    {
        [Fact]
        public void NoFlag()
        {
            Assert.Null(Judge("It is 2026 now.", Track(1994)));
            Assert.Null(Judge("Twenty twenty-six, can you believe it.", Track(1994)));
        }
    }

    // AC6 — the crossing track's year
    public sealed class ScenarioTheCrossingTrack
    {
        [Fact]
        public void NoFlag()
        {
            var track = Track(1994, crossing: Track(2001, title: "Next Up"));
            Assert.Null(Judge("Next is from 2001.", track));
            Assert.Null(Judge("Next is from 2002.", track));
        }

        [Fact]
        public void ACrossingTitleYearIsAllowed() =>
            Assert.Null(Judge("Next is from 1988.", Track(1994, crossing: Track(2001, title: "Summer of 1988"))));
    }

    // AC7 — spelled-out years
    public sealed class ScenarioSpelledOut
    {
        [Theory]
        [InlineData("nineteen seventy-two", 1972)]
        [InlineData("nineteen seventy two", 1972)]
        [InlineData("Nineteen Seventy-Two", 1972)]
        [InlineData("nineteen oh five", 1905)]
        [InlineData("nineteen hundred", 1900)]
        [InlineData("nineteen hundred and five", 1905)]
        [InlineData("nineteen seventy", 1970)]
        [InlineData("nineteen eleven", 1911)]
        [InlineData("two thousand and ten", 2010)]
        [InlineData("two thousand ten", 2010)]
        [InlineData("two thousand and five", 2005)]
        [InlineData("two thousand twenty-six", 2026)]
        [InlineData("twenty twenty-six", 2026)]
        [InlineData("twenty ten", 2010)]
        [InlineData("twenty oh five", 2005)]
        [InlineData("1972", 1972)]
        [InlineData("nineteen ninety-four's", 1994)]
        [InlineData("nineteen seventy-two's", 1972)]
        [InlineData("twenty twenty-four’s", 2024)]
        [InlineData("two thousand five's", 2005)]
        [InlineData("two thousand twenty-five's", 2025)]
        [InlineData("nineteen oh five's", 1905)]
        public void TheyAreReadAsYears(string spoken, int year) =>
            Assert.Equal([year], YearReader.Read($"It was {spoken}, I think."));

        [Fact]
        public void APossessiveYearTheCatalogHasIsNotFlagged() =>
            Assert.Null(Judge("Here's nineteen ninety-four's Blue Album.", Track(1994)));

        [Theory]
        [InlineData("It was twenty ten.")]
        [InlineData("It was two thousand and ten.")]
        public void TheyAreJudgedAsYears(string line) => Assert.NotNull(Judge(line, Track(1994)));

        [Fact]
        public void APossessiveTeenYearIsNotReadSoNotFlagged() =>
            Assert.Null(Judge("Here's two thousand and ten's biggest hit.", Track(2010)));

        [Fact]
        public void ATwentyTensDecadeIsNotFlagged() =>
            Assert.Null(Judge("Hits of the twenty tens, starting with this one.", Track(2015)));

        [Fact]
        public void ADecadeFollowedByACountIsNotReadAsAYear() =>
            Assert.Null(Judge("Here's one of the nineteen seventy's two biggest singles.", Track(1975)));

        // A phrase that ends on a decade word ("ten's", "seventies") yields no year at all, not a shorter one.
        [Theory]
        [InlineData("nineteen seventy's")]
        [InlineData("nineteen seventy’s")]
        [InlineData("nineteen seventys")]
        [InlineData("the seventies")]
        [InlineData("nineteen seventies")]
        [InlineData("twenty twenty's")]
        [InlineData("nineteen eleven's")]
        [InlineData("two thousand and ten's")]
        [InlineData("two thousand ten's")]
        [InlineData("two thousand twenty's")]
        [InlineData("two thousand eleven’s")]
        [InlineData("the 1970’s")]
        [InlineData("1970s")]
        [InlineData("the nineteen seventy's two biggest singles")]
        [InlineData("twenty twenty's three best albums")]
        [InlineData("nineteen sixty's five number ones")]
        [InlineData("two thousand twenty's five")]
        [InlineData("the two thousand teens")]
        [InlineData("nineteen hundred twenties")]
        [InlineData("the twenty tens")]
        [InlineData("the twenty twenties")]
        [InlineData("the sixties")]
        [InlineData("the eighties")]
        [InlineData("the two thousand tens")]
        [InlineData("the two thousand and tens")]
        [InlineData("nineteen hundred tens")]
        [InlineData("the two thousand aughts")]
        public void DecadesAreNotYears(string text) => Assert.Empty(YearReader.Read($"There were {text}."));

        [Theory]
        [InlineData("twenty five")]
        [InlineData("nineteen")]
        [InlineData("nineteen songs today")]
        [InlineData("two songs")]
        [InlineData("12345")]
        [InlineData("1,994")]
        [InlineData("$2000")]
        [InlineData("two thousand five hundred people")]
        [InlineData("two thousand three hundred miles")]
        [InlineData("two thousand twenty five hundred miles")]
        [InlineData("two thousand listeners")]
        [InlineData("the year two thousand")]
        [InlineData("two thousand")]
        public void OrdinaryNumbersAreNotYears(string text) => Assert.Empty(YearReader.Read($"There were {text}."));
    }

    // AC8 — the list
    public sealed class ScenarioTheList : IAsyncLifetime
    {
        private TalkList<RuleVerdict> verdicts = TalkList<RuleVerdict>.Empty;
        private TalkRuleSwitchResult switchedOff;
        private TalkList<RuleVerdict> verdictsAfterSwitch = TalkList<RuleVerdict>.Empty;

        public async Task InitializeAsync()
        {
            var rule = new YearsBelongRule();
            var switches = new InMemoryTalkRuleSwitches();
            var book = new TalkRuleBook([rule], switches, new CapturingLogger<TalkRuleBook>());
            var snapshot = TalkSnapshots.DjLine("From 1972.") with { Track = Track(1994) };
            verdicts = await book.JudgeAsync(snapshot, CancellationToken.None);
            switchedOff = await new TalkRuleSwitchboard([rule], switches)
                .SwitchAsync("years-belong", TalkKinds.DjLine, false, CancellationToken.None);
            verdictsAfterSwitch = await book.JudgeAsync(snapshot, CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ItIsListedForDjLinesOnByDefault()
        {
            var rule = new YearsBelongRule();
            Assert.Equal("Years that belong", rule.Describe().Name);
            Assert.Equal(TalkKinds.DjLine, rule.CanCover);
            Assert.Equal(TalkKinds.DjLine, rule.OnByDefault);
            Assert.True(Assert.Single(verdicts).SwitchedOn);
        }

        [Fact]
        public void ItCanBeSwitchedOff()
        {
            Assert.Equal(TalkRuleSwitchResult.Stored, switchedOff);
            Assert.False(Assert.Single(verdictsAfterSwitch).SwitchedOn);
        }
    }

    // Sad path
    // AC9 — a decade
    public sealed class ScenarioADecade
    {
        [Theory]
        [InlineData("Straight from the seventies.")]
        [InlineData("Straight from the 1970s.")]
        [InlineData("Straight from the 1970's.")]
        [InlineData("Straight from the 1970’s.")]
        [InlineData("Straight from the nineteen seventy's.")]
        [InlineData("Straight from the nineteen seventy’s.")]
        [InlineData("Straight from the nineteen seventies.")]
        public void NoFlag(string line)
        {
            Assert.Empty(YearReader.Read(line));
            Assert.Null(Judge(line, Track(1994)));
        }
    }

    // Sad path
    // AC10 — no track, or a track with no year
    public sealed class ScenarioNoTrackYear
    {
        [Fact]
        public void NoFlag()
        {
            Assert.Null(Judge("Back in 1972.", null));
            Assert.Null(Judge("Back in 1972.", NoYear));
        }
    }
}
