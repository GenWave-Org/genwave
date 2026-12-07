// STORY-575 AC6, AC8, AC9 — The writer fills the opener inputs (SPEC F220.33 · PLAN T812)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.Host.Tests.Specs;

public static class FeatureWriterFillsOpenerInputs
{
    // AC6 — a DJ line written on the running host
    public sealed class ScenarioADjLine
    {
        [Fact(Skip = "pending: T812")]
        public void ItsStoredSnapshotCarriesTheOpenerInputs() { }

        [Fact(Skip = "pending: T812")]
        public void TheUsualOpenersAreReadOncePerDjPerShift() { }
    }

    // Sad path
    // AC8 — a chat or an ad
    public sealed class ScenarioNotADjLine
    {
        [Fact(Skip = "pending: T812")]
        public void TheOpenerInputsAreNull() { }
    }

    // Sad path
    // AC9 — the opener read throws
    public sealed class ScenarioTheStoreFails
    {
        [Fact(Skip = "pending: T812")]
        public void TheLineIsStillWritten() { }

        [Fact(Skip = "pending: T812")]
        public void TheInputsAreNull() { }

        [Fact(Skip = "pending: T812")]
        public void AWarningIsLogged() { }
    }
}
