// STORY-575 AC1–AC5 — The opener history reader over station.utterance (SPEC F220.33 · PLAN T811)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureOpenerHistoryReader
{
    // AC1 — 100 lines in the 7 days before the shift: 60 "oh gang", 4 "hey there"
    public sealed class ScenarioUsualOpeners
    {
        [Fact(Skip = "pending: T811")]
        public void OnlyTheFivePercentOpenerIsUsual() { }
    }

    // AC2 — 30 "ah 2026" lines, all inside the current shift
    public sealed class ScenarioBeforeTheShiftOnly
    {
        [Fact(Skip = "pending: T811")]
        public void ItIsNotAUsualOpener() { }
    }

    // AC3 — fewer than 20 lines in the window
    public sealed class ScenarioTooFewLines
    {
        [Fact(Skip = "pending: T811")]
        public void TheHistorySaysTooFew() { }
    }

    // AC4 — six accepted lines this shift
    public sealed class ScenarioRecentOpeners
    {
        [Fact(Skip = "pending: T811")]
        public void TheLastFourAreReturnedNewestFirst() { }

        [Fact(Skip = "pending: T811")]
        public void TemplateFallbackLinesAreLeftOut() { }
    }

    // AC5 — a break with no shift
    public sealed class ScenarioNoShift
    {
        [Fact(Skip = "pending: T811")]
        public void TheRecentOpenersComeFromTheLastSixtyMinutes() { }
    }
}
