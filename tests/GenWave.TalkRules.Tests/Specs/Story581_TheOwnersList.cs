// STORY-581 AC1, AC3, AC5, AC7, AC9, AC11, AC12 — Shipped entries plus the owner's changes (SPEC F221.10, .12, .15 · PLAN T827)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureTheOwnersList
{
    // AC1 — one entry added, one shipped entry removed
    public sealed class ScenarioTheListIsRead
    {
        [Fact(Skip = "pending: T827")]
        public void AnAddedEntryIsMarkedAdded() { }

        [Fact(Skip = "pending: T827")]
        public void AShippedEntryIsMarkedShipped() { }

        [Fact(Skip = "pending: T827")]
        public void ARemovedEntryIsOffTheList() { }

        [Fact(Skip = "pending: T827")]
        public void ARemovedEntryIsReportedAsRemoved() { }
    }

    // AC3 — "Get READY, to!"
    public sealed class ScenarioAnEntryIsTidied
    {
        [Fact(Skip = "pending: T827")]
        public void ItIsStoredAsGetReadyTo() { }
    }

    // AC5 — a removed shipped entry is added
    public sealed class ScenarioPutBack
    {
        [Fact(Skip = "pending: T827")]
        public void ItIsOnTheListAsShipped() { }
    }

    // AC7 — an entry already on the list
    public sealed class ScenarioAlreadyThere
    {
        [Fact(Skip = "pending: T827")]
        public void NothingIsStored() { }
    }

    // Sad path
    // AC9 — a bad entry
    public sealed class ScenarioABadEntry
    {
        [Fact(Skip = "pending: T827")]
        public void NoWordsIsRefused() { }

        [Fact(Skip = "pending: T827")]
        public void SixWordsIsRefused() { }

        [Fact(Skip = "pending: T827")]
        public void SixtyOneCharactersIsRefused() { }

        [Fact(Skip = "pending: T827")]
        public void TheHundredAndFirstEntryIsRefused() { }
    }

    // Sad path
    // AC11 — an entry with a line break
    public sealed class ScenarioALineBreak
    {
        [Fact(Skip = "pending: T827")]
        public void NoLineBreakIsStored() { }
    }

    // Sad path
    // AC12 — the store fails
    public sealed class ScenarioTheStoreFails
    {
        [Fact(Skip = "pending: T827")]
        public void TheLastListReadIsUsed() { }

        [Fact(Skip = "pending: T827")]
        public void WithNoneReadTheShippedListIsUsed() { }

        [Fact(Skip = "pending: T827")]
        public void AWarningIsLogged() { }
    }
}
