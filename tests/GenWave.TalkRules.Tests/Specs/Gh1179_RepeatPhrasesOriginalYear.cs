// gh-#1179 — The repeat-phrases rule hands the track's original year to the shared repeat check.

using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureRepeatPhrasesOriginalYear
{
    private const string Line = "from nineteen eighty three naturally the";
    private static readonly DateTimeOffset Then = new(2026, 12, 15, 12, 0, 0, TimeSpan.FromHours(-6));

    private static RuleFlag? Judge(int? originalYear)
    {
        var snapshot = TalkSnapshots.DjLine(Line);
        return new RepeatPhrasesRule(new RepetitionCheck()).Judge(snapshot with
        {
            Track = new TalkTrack("Song", "Artist", "Album", 2010, null, originalYear),
            Speakers = new TalkList<TalkSpeaker>([new TalkSpeaker(1, "Sunrise Sal", TalkList<string>.Empty)]),
            RecentLines = new TalkList<TalkRecentLine>([new TalkRecentLine(1, "oh from nineteen eighty three naturally the crowd cheered", Then)]),
            Station = new TalkStation("GenWave", "friendly"),
        });
    }

    public sealed class ScenarioTheOriginalYear
    {
        [Fact]
        public void ItsWordsMakeNoRepeat() => Assert.Null(Judge(1983));

        [Fact]
        public void WithoutOneTheSameWordsAreARepeat() => Assert.NotNull(Judge(null));
    }
}
