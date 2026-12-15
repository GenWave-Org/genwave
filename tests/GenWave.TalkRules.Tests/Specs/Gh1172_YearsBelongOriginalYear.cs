// gh-#1172 — The original release year counts as a year that belongs.
//
// The catalog year is often a reissue year (Led Zeppelin IV tagged 2008). The track's original year, give or take one, is allowed too,
// and the ask never names a year.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureYearsBelongOriginalYear
{
    private static TalkTrack Track(int? year, int? originalYear) => new("Song", "Artist", "Album", year, null, originalYear);

    private static RuleFlag? Judge(string line, TalkTrack track) =>
        new YearsBelongRule().Judge(TalkSnapshots.DjLine(line) with { Track = track });

    // Given a catalog year of 2008 (a reissue) and an original year of 1971
    public sealed class ScenarioAReissue
    {
        [Theory]
        [InlineData("1970")]
        [InlineData("1971")]
        [InlineData("1972")]
        [InlineData("nineteen seventy-one")]
        [InlineData("2008")]
        public void TheOriginalYearAndTheCatalogYearPass(string year) =>
            Assert.Null(Judge($"From {year}, this one.", Track(2008, 1971)));

        [Fact]
        public void AYearThatIsNeitherStillFlags() =>
            Assert.NotNull(Judge("Back in 1985, it was new.", Track(2008, 1971)));

        [Fact]
        public void TheAskNamesNoYear()
        {
            var flag = Judge("Back in 1985, it was new.", Track(2008, 1971));

            Assert.NotNull(flag);
            Assert.Equal("Leave the year out.", flag.Ask);
            Assert.DoesNotContain(flag.Ask, char.IsDigit);
        }
    }

    // Given no original year
    public sealed class ScenarioNoOriginalYear
    {
        [Fact]
        public void TheOriginalYearIsNotAssumed() => Assert.NotNull(Judge("Back in 1971, it was new.", Track(2008, null)));

        [Fact]
        public void TheCatalogYearStillPasses() => Assert.Null(Judge("From 2008, this one.", Track(2008, null)));
    }
}
