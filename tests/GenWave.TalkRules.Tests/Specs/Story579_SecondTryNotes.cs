// STORY-579 — Every second try knows the list: the rule book and the rule's note (SPEC F221.8 · PLAN T818, T819)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureSecondTryNotes
{
    // AC2 — two switched-on rules offer a note
    public sealed class ScenarioTwoNotes
    {
        [Fact(Skip = "pending: T818")]
        public void TheyAreSortedByRuleId() { }
    }

    // AC1 — the overused-words note
    public sealed class ScenarioTheOverusedWordsNote
    {
        [Fact(Skip = "pending: T819")]
        public void ItNamesTheWholeList() { }

        [Fact(Skip = "pending: T819")]
        public void ItIsOfferedWhenAnotherRuleFlaggedTheLine() { }
    }

    // Sad path
    // AC5 — nothing to add
    public sealed class ScenarioNothingToAdd
    {
        [Fact(Skip = "pending: T818")]
        public void ASwitchedOffRuleAddsNone() { }

        [Fact(Skip = "pending: T818")]
        public void ARuleThatDoesNotCoverTheKindAddsNone() { }

        [Fact(Skip = "pending: T819")]
        public void AnEmptyListAddsNone() { }
    }

    // Sad path
    // AC6 — a note that throws
    public sealed class ScenarioAThrowingNote
    {
        [Fact(Skip = "pending: T818")]
        public void TheOtherNotesAreKept() { }

        [Fact(Skip = "pending: T818")]
        public void AWarningNamesTheRule() { }
    }
}
