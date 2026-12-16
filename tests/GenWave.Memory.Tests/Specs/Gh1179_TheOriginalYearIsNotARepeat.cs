// GH-1179 — The original year is not a repeat (SPEC F218.11 · gh-#1172 follow-up)
//
// BDD specification — xUnit.
// entry point: IRepetitionCheck (pure)

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

namespace GenWave.Memory.Tests.Specs;

public static class FeatureTheOriginalYearIsNotARepeat
{
    static readonly IRepetitionCheck Check = new RepetitionCheck();

    const string Spoken = "from nineteen eighty three naturally the";
    const string RecentSpoken = "oh from nineteen eighty three naturally the crowd cheered";

    // The only fresh word of the shared run is "naturally"; beside year facts it needs a second one.
    public sealed class ScenarioTheOriginalYearsWordsAreExempt
    {
        readonly RepetitionResult exempt = Check.Check(
            Spoken, new RepetitionContext([RecentSpoken], [], Year: 2010, OriginalYear: 1983));

        readonly RepetitionResult unknown = Check.Check(
            Spoken, new RepetitionContext([RecentSpoken], [], Year: 2010));

        readonly RepetitionResult digits = Check.Check(
            "in 1983 it was the",
            new RepetitionContext(["so in 1983 it was the thing"], [], Year: 2010, OriginalYear: 1983));

        readonly RepetitionResult digitsUnknown = Check.Check(
            "in 1983 it was the",
            new RepetitionContext(["so in 1983 it was the thing"], [], Year: 2010));

        [Fact]
        public void SpokenWordsOfTheOriginalYearAreNoHit() => Assert.False(exempt.IsHit);

        [Fact]
        public void WithoutAnOriginalYearTheSameWordsStillHit() => Assert.True(unknown.IsHit);

        [Fact]
        public void DigitsOfTheOriginalYearAreNoHit() => Assert.False(digits.IsHit);

        [Fact]
        public void WithoutAnOriginalYearTheDigitsStillHit() => Assert.True(digitsUnknown.IsHit);
    }

    // Pairing is per year: "seventy" (1978) beside "two" (2002) is not a year fact.
    public sealed class ScenarioYearsDoNotPairAcrossEachOther
    {
        readonly RepetitionResult result = Check.Check(
            "of the seventy two of",
            new RepetitionContext(["so of the seventy two of them"], [], Year: 2002, OriginalYear: 1978));

        [Fact]
        public void ARunOnlyAPairAcrossYearsWouldHideStillHits() => Assert.True(result.IsHit);
    }

    // The tag year keeps its exemption, and an equal or empty original year changes nothing.
    public sealed class ScenarioTheTagYearIsUnchanged
    {
        const string Line = "from twenty ten naturally the";
        const string Recent = "oh from twenty ten naturally the crowd cheered";

        readonly RepetitionResult both = Check.Check(
            Line, new RepetitionContext([Recent], [], Year: 2010, OriginalYear: 1983));

        readonly RepetitionResult same = Check.Check(
            Line, new RepetitionContext([Recent], [], Year: 2010, OriginalYear: 2010));

        readonly RepetitionResult zero = Check.Check(
            Line, new RepetitionContext([Recent], [], Year: 2010, OriginalYear: 0));

        [Fact]
        public void TheTagYearIsStillExempt() => Assert.False(both.IsHit);

        [Fact]
        public void AnEqualOriginalYearChangesNothing() => Assert.False(same.IsHit);

        [Fact]
        public void AZeroOriginalYearChangesNothing() => Assert.False(zero.IsHit);
    }
}
