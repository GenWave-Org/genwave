// STORY-581 AC2, AC4 — The change store (SPEC F221.10 · PLAN T826)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureTalkWordStore
{
    // AC2 — an entry is added
    [Trait("Category", "Integration")]
    public sealed class ScenarioAnEntryIsAdded
    {
        [Fact(Skip = "pending: T826")]
        public void TheNextReadSeesItWithNoRestart() { }
    }

    // AC4 — a shipped entry is removed and the migration runs again
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheMigrationRunsAgain
    {
        [Fact(Skip = "pending: T826")]
        public void TheEntryIsStillRemoved() { }
    }

    // the script and its mirror in db/06
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheMirror
    {
        [Fact(Skip = "pending: T826")]
        public void TheTextIsEqual() { }
    }

    // Sad path
    // the write fails
    [Trait("Category", "Integration")]
    public sealed class ScenarioAFailedWrite
    {
        [Fact(Skip = "pending: T826")]
        public void TheCachedListIsUnchanged() { }
    }
}
