// STORY-580 — Our own prompt stops handing out the phrase (SPEC F221.18 · PLAN T820)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.Tts.Tests.Specs;

public static class FeatureOwnWordsForAChangeOfPace
{
    // AC1 — a track picked as a change of pace
    public sealed class ScenarioAChangeOfPacePick
    {
        [Fact(Skip = "pending: T820")]
        public void ThePromptAsksForTheDjsOwnWords() { }
    }

    // Sad path
    // AC2 — the old example
    public sealed class ScenarioTheOldExample
    {
        [Fact(Skip = "pending: T820")]
        public void ItIsNotInThePrompt() { }
    }

    // Sad path
    // AC3 — no complaint about the pick
    public sealed class ScenarioNoComplaint
    {
        [Fact(Skip = "pending: T820")]
        public void ThePromptStillForbidsIt() { }
    }

    // Sad path
    // AC4 — the golden prompts
    public sealed class ScenarioNoPromptSeedsAListedEntry
    {
        [Fact(Skip = "pending: T820")]
        public void NoGoldenPromptHoldsAShippedEntry() { }
    }
}
