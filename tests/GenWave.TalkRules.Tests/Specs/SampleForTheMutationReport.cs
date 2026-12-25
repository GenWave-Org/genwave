// Throwaway: one useful and one useless test, to see what the mutation report says about each (STORY-591 AC6).

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureSampleForTheMutationReport
{
    private const string Line = "Straight out of 1987, here's Metallica.";

    private static RuleFlag? Judge() =>
        new YearsBelongRule().Judge(TalkSnapshots.DjLine(Line) with { Track = new("Song", "Metallica", "Album", null, null, null) });

    public sealed class ScenarioTheLineNamesAWrongYear
    {
        [Fact]
        public void UsefulTheYearIsFlagged() => Assert.Equal("1987", Judge()?.Evidence);

        [Fact]
        public void UselessTheAnswerIsIgnored()
        {
            Judge();
            Assert.NotEmpty(Line);
        }
    }

    // Describe only returns text, so no change to it can crash.
    public sealed class ScenarioTheRuleDescribesItself
    {
        [Fact]
        public void UsefulTheNameIsChecked() => Assert.Equal("Leaves the next song to the intro", new NextSongRule().Describe().Name);

        [Fact]
        public void UselessTheDescriptionIsIgnored()
        {
            new NextSongRule().Describe();
            Assert.NotEmpty(Line);
        }
    }
}
