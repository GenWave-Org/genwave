// gh-#1165 — Years on a track with no year tag
//
// A track with no catalog year is judged like any other: the line may only say years from the allowed list
// (original year, crossing track, this year, title, album, offered facts, owner's message). A break with no track is not judged.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureYearsOnAnUntaggedTrack
{
    private static TalkTrack Untagged(string title = "Song", int? originalYear = null) =>
        new(title, "Metallica", "Album", null, null, originalYear);

    // The fixture clock reads 2026.
    private static RuleFlag? Judge(string line, TalkTrack? track, TalkList<string>? facts = null) =>
        new YearsBelongRule().Judge(TalkSnapshots.DjLine(line) with { Track = track, Facts = facts });

    // Happy path
    public sealed class ScenarioTheLineNamesNoYear
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge("Here's Metallica.", Untagged()));
    }

    public sealed class ScenarioTheLineSaysThisYear
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge("Here's Metallica, still going in 2026.", Untagged()));
    }

    public sealed class ScenarioTheOriginalYearIsKnown
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge("Straight out of 1991, here's Metallica.", Untagged(originalYear: 1991)));
    }

    public sealed class ScenarioTheYearIsInTheTitle
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge("Here's 1979, from Metallica.", Untagged(title: "1979")));
    }

    public sealed class ScenarioTheYearIsInAnOfferedFact
    {
        [Fact]
        public void NoFlag() =>
            Assert.Null(Judge("In 1987 it happened.", Untagged(), new TalkList<string>(["The band played a gig in 1987."])));
    }

    public sealed class ScenarioThereIsNoTrack
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge("Straight out of 1987, here's Metallica.", null));
    }

    // Sad path
    public sealed class ScenarioTheLineNamesAYearForAnUntaggedTrack
    {
        private readonly RuleFlag? flag = Judge("Straight out of 1987, here's Metallica.", Untagged());

        [Fact]
        public void TheLineIsFlagged() => Assert.NotNull(flag);

        [Fact]
        public void TheEvidenceNamesTheYear() => Assert.Equal("1987", flag?.Evidence);
    }
}
