// STORY-578 — A line with an overused word is asked again (SPEC F221.1–.7, .11, .13 · PLAN T817, T819)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureOverusedWords
{
    // AC1 — a DJ's first try says "a timeless song"
    public sealed class ScenarioAListedWord
    {
        [Fact(Skip = "pending: T819")]
        public void TheLineIsFlagged() { }

        [Fact(Skip = "pending: T819")]
        public void TheAskNamesTheWord() { }

        [Fact(Skip = "pending: T819")]
        public void TheEvidenceIsTheWord() { }
    }

    // AC2 — a line holds two listed entries
    public sealed class ScenarioTwoListedEntries
    {
        [Fact(Skip = "pending: T819")]
        public void TheAskNamesTheFirst() { }

        [Fact(Skip = "pending: T819")]
        public void TheAskNamesTheSecond() { }
    }

    // AC3 — "You're in for a treat!"
    public sealed class ScenarioAListedPhrase
    {
        [Fact(Skip = "pending: T819")]
        public void TheLineIsFlagged() { }
    }

    // AC4 — "Timeless!"
    public sealed class ScenarioCaseAndPunctuation
    {
        [Fact(Skip = "pending: T819")]
        public void TheLineIsFlagged() { }
    }

    // AC5 — one line of a first-try chat has a listed word
    public sealed class ScenarioAChat
    {
        [Fact(Skip = "pending: T819")]
        public void TheChatIsFlagged() { }
    }

    // AC6 — what the rule covers
    public sealed class ScenarioTheRuleIsListed
    {
        [Fact(Skip = "pending: T819")]
        public void ItCoversDjLinesAndChatsOnly() { }

        [Fact(Skip = "pending: T819")]
        public void ItIsOnByDefaultForBoth() { }
    }

    // F221.11 — the shipped list
    public sealed class ScenarioTheShippedList
    {
        [Fact(Skip = "pending: T817")]
        public void ItHoldsTheEighteenEntries() { }

        [Fact(Skip = "pending: T817")]
        public void EveryEntryIsAlreadyTidied() { }
    }

    // AC8 — a stored row is judged again
    public sealed class ScenarioAStoredRow
    {
        [Fact(Skip = "pending: T817")]
        public void TheListSurvivesTheRoundTrip() { }

        [Fact(Skip = "pending: T817")]
        public void ARowStoredWithoutTheListStillReads() { }

        [Fact(Skip = "pending: T819")]
        public void JudgingItAgainGivesTheSameVerdict() { }
    }

    // Sad path
    // AC9 — "unleashed" with only "unleash" listed
    public sealed class ScenarioAnotherFormOfTheWord
    {
        [Fact(Skip = "pending: T819")]
        public void NoFlag() { }
    }

    // Sad path
    // AC10 — "journey" is listed and the word is part of a name
    public sealed class ScenarioAName
    {
        [Fact(Skip = "pending: T819")]
        public void TheTracksArtistDoesNotCount() { }

        [Fact(Skip = "pending: T819")]
        public void TheTracksTitleDoesNotCount() { }

        [Fact(Skip = "pending: T819")]
        public void TheTracksAlbumDoesNotCount() { }

        [Fact(Skip = "pending: T819")]
        public void TheCrossingTracksNamesDoNotCount() { }

        [Fact(Skip = "pending: T819")]
        public void ADjsNameDoesNotCount() { }

        [Fact(Skip = "pending: T819")]
        public void TheStationsNameDoesNotCount() { }
    }

    // Sad path
    // AC10 — "what a journey" over an ABBA track
    public sealed class ScenarioTheSameWordOutsideAName
    {
        [Fact(Skip = "pending: T819")]
        public void TheLineIsFlagged() { }
    }

    // Sad path
    // AC11 — a DJ whose card phrases hold "legendary"
    public sealed class ScenarioTheDjsOwnCatchphrase
    {
        [Fact(Skip = "pending: T819")]
        public void ThatDjIsNotFlagged() { }

        [Fact(Skip = "pending: T819")]
        public void TheOtherDjInTheChatIsFlagged() { }
    }

    // Sad path
    // AC12 — a second try or a preview
    public sealed class ScenarioNotAFirstTryOnAir
    {
        [Fact(Skip = "pending: T819")]
        public void ASecondTryIsNotFlagged() { }

        [Fact(Skip = "pending: T819")]
        public void APreviewIsNotFlagged() { }
    }

    // Sad path
    // AC13 — there is no list
    public sealed class ScenarioNoList
    {
        [Fact(Skip = "pending: T819")]
        public void AnEmptyListFlagsNothing() { }

        [Fact(Skip = "pending: T819")]
        public void ARowWithNoListFlagsNothing() { }
    }
}
