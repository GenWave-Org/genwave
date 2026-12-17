// STORY-581 — The owner edits the list, on the running host over Postgres (SPEC F221.12, .14–.16 · PLAN T829)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.Host.Tests.Specs;

public static class FeatureTheOwnerEditsTheList
{
    // AC1 — the list
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheListIsServed
    {
        [Fact(Skip = "pending: T829")]
        public void ItHoldsTheShippedEntries() { }

        [Fact(Skip = "pending: T829")]
        public void ItHoldsTheRemovedEntries() { }
    }

    // AC2 — "banger" is added
    [Trait("Category", "Integration")]
    public sealed class ScenarioAWordIsAdded
    {
        [Fact(Skip = "pending: T829")]
        public void TheNextWrittenLineIsFlaggedForIt() { }
    }

    // AC4, AC5 — a shipped entry is removed, then put back
    [Trait("Category", "Integration")]
    public sealed class ScenarioRemovedAndPutBack
    {
        [Fact(Skip = "pending: T829")]
        public void RemovedItIsOffTheList() { }

        [Fact(Skip = "pending: T829")]
        public void PutBackItIsOnTheList() { }
    }

    // AC6 — usage
    [Trait("Category", "Integration")]
    public sealed class ScenarioUsage
    {
        [Fact(Skip = "pending: T829")]
        public void ItGivesTheCounts() { }
    }

    // AC7 — a listed entry is added again
    [Trait("Category", "Integration")]
    public sealed class ScenarioAlreadyThere
    {
        [Fact(Skip = "pending: T829")]
        public void TheAnswerIs200() { }
    }

    // Sad path
    // AC8 — not signed in
    [Trait("Category", "Integration")]
    public sealed class ScenarioNotSignedIn
    {
        [Fact(Skip = "pending: T829")]
        public void ReadingTheListIs401() { }

        [Fact(Skip = "pending: T829")]
        public void AddingIs401() { }

        [Fact(Skip = "pending: T829")]
        public void RemovingIs401() { }

        [Fact(Skip = "pending: T829")]
        public void UsageIs401() { }
    }

    // Sad path
    // AC9 — a bad entry
    [Trait("Category", "Integration")]
    public sealed class ScenarioABadEntry
    {
        [Fact(Skip = "pending: T829")]
        public void TheAnswerIs400() { }

        [Fact(Skip = "pending: T829")]
        public void TheReasonIsPlain() { }
    }

    // Sad path
    // AC10 — an entry that is not on the list
    [Trait("Category", "Integration")]
    public sealed class ScenarioNotOnTheList
    {
        [Fact(Skip = "pending: T829")]
        public void RemovingItIs404() { }
    }
}
