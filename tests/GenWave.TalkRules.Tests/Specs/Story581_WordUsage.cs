// STORY-581 AC6 — How often a word aired last week (SPEC F221.16 · PLAN T828)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureWordUsage
{
    // AC6 — a week of stored rows
    public sealed class ScenarioAWeekOfRows
    {
        [Fact(Skip = "pending: T828")]
        public void TheCountEqualsTheRulesOwnMatches() { }

        [Fact(Skip = "pending: T828")]
        public void ItCountsTheLinesChecked() { }

        [Fact(Skip = "pending: T828")]
        public void ItCountsTheDjs() { }

        [Fact(Skip = "pending: T828")]
        public void TheExamplesAreTheThreeNewest() { }
    }

    // Sad path
    // rows that do not count
    public sealed class ScenarioRowsThatDoNotCount
    {
        [Fact(Skip = "pending: T828")]
        public void ALineThatDidNotAirIsLeftOut() { }

        [Fact(Skip = "pending: T828")]
        public void AnAdIsLeftOut() { }

        [Fact(Skip = "pending: T828")]
        public void ARowOverSevenDaysOldIsLeftOut() { }

        [Fact(Skip = "pending: T828")]
        public void AUseInsideANameIsLeftOut() { }
    }
}
