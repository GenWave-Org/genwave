// STORY-578 AC7, AC14 and STORY-579 AC1–AC5, AC7 — The writers use the list on the running host (SPEC F221.6, .8, .9, .12, .13 · PLAN T821)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.Host.Tests.Specs;

public static class FeatureWriterUsesTheWordList
{
    // STORY-578 AC7 — talk written on the running host
    public sealed class ScenarioTheStoredSnapshot
    {
        [Fact(Skip = "pending: T821")]
        public void ADjLinesFirstTryCarriesTheList() { }

        [Fact(Skip = "pending: T821")]
        public void ItsSecondTryCarriesTheSameList() { }

        [Fact(Skip = "pending: T821")]
        public void AChatCarriesTheList() { }

        [Fact(Skip = "pending: T821")]
        public void ItIsCarriedWithTheRuleOff() { }
    }

    // STORY-579 AC1, AC2 — a DJ line flagged only by another rule
    public sealed class ScenarioFlaggedByAnotherRule
    {
        [Fact(Skip = "pending: T821")]
        public void TheSecondPromptNamesTheList() { }

        [Fact(Skip = "pending: T821")]
        public void TheNoteComesAfterTheAsks() { }
    }

    // STORY-579 AC3 — a flagged chat
    public sealed class ScenarioAFlaggedChat
    {
        [Fact(Skip = "pending: T821")]
        public void TheSecondPromptNamesTheList() { }
    }

    // STORY-579 AC4 — the first prompt
    public sealed class ScenarioTheFirstPrompt
    {
        [Fact(Skip = "pending: T821")]
        public void ItNeverNamesTheList() { }
    }

    // Sad path
    // STORY-579 AC5 — the rule is switched off
    public sealed class ScenarioTheRuleIsOff
    {
        [Fact(Skip = "pending: T821")]
        public void TheSecondPromptDoesNotNameTheList() { }
    }

    // Sad path
    // STORY-579 AC7 — the second try still says a listed word
    public sealed class ScenarioAStubbornWord
    {
        [Fact(Skip = "pending: T821")]
        public void TheLineIsAccepted() { }

        [Fact(Skip = "pending: T821")]
        public void NoTemplateCopyIsUsed() { }
    }

    // Sad path
    // STORY-578 AC14 — the list can't be read
    public sealed class ScenarioTheListReadFails
    {
        [Fact(Skip = "pending: T821")]
        public void TheLineIsStillWritten() { }

        [Fact(Skip = "pending: T821")]
        public void AWarningIsLogged() { }
    }
}
