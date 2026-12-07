// STORY-575 AC7 — Opener history rides the snapshot (SPEC F220.33 · PLAN T811)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureOpenerInputsRoundTrip
{
    // AC7 — stored and read back
    public sealed class ScenarioASnapshotWithOpenerInputs
    {
        [Fact(Skip = "pending: T811")]
        public void TheInputsAreUnchanged() { }

        [Fact(Skip = "pending: T811")]
        public void ASnapshotStoredWithoutThemReadsNull() { }
    }
}
