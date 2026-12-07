// STORY-573 — Varied openers (SPEC F220.31, amended 2026-12-06 · PLAN T807)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureVariedOpeners
{
    // AC1 — an unusual opener already opens 2 of the DJ's last 4 lines this shift
    public sealed class ScenarioTheSameUnusualOpenerAgain
    {
        [Fact(Skip = "pending: T807")]
        public void TheNextLineIsFlagged() { }
    }

    // AC2 — the prompt
    public sealed class ScenarioThePromptIsShaped
    {
        [Fact(Skip = "pending: T807")]
        public void ItSaysDontStartWithTheRepeatingUnusualOpener() { }

        [Fact(Skip = "pending: T807")]
        public void ItNeverListsAUsualOpener() { }

        [Fact(Skip = "pending: T807")]
        public void WithNoUnusualRepeatItAddsNothing() { }
    }

    // AC3 — a week shaped like 11-28→12-05, replayed
    public sealed class ScenarioAWeekReplayed
    {
        [Fact(Skip = "pending: T807")]
        public void UnderFivePercentOfDjLinesAreFlagged() { }

        [Fact(Skip = "pending: T807")]
        public void AnAhTwentyTwentySixRunIsFlagged() { }
    }

    // Sad path
    // AC5 — a signature greeting opens five lines in a row
    public sealed class ScenarioASignatureGreeting
    {
        [Fact(Skip = "pending: T807")]
        public void NoFlag() { }
    }

    // Sad path
    // AC6 — another DJ used that opener
    public sealed class ScenarioAnotherDjsOpener
    {
        [Fact(Skip = "pending: T807")]
        public void NoFlag() { }
    }

    // Sad path
    // AC7 — the same opener only in an earlier shift
    public sealed class ScenarioAnEarlierShift
    {
        [Fact(Skip = "pending: T807")]
        public void NoFlag() { }
    }

    // Sad path
    // AC8 — a snapshot with no opener inputs
    public sealed class ScenarioNoOpenerInputs
    {
        [Fact(Skip = "pending: T807")]
        public void NoFlag() { }
    }

    // Sad path
    // AC9 — a one-word line
    public sealed class ScenarioAOneWordLine
    {
        [Fact(Skip = "pending: T807")]
        public void NoFlag() { }
    }
}
