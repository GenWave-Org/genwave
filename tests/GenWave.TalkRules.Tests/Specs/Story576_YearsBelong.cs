// STORY-576 — A year is only said when it belongs (SPEC F220.32 · PLAN T813)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureYearsBelong
{
    // AC1 — catalog year 1994, the line says "nineteen seventy-two"
    public sealed class ScenarioAWrongYear
    {
        [Fact(Skip = "pending: T813")]
        public void TheLineIsFlagged() { }

        [Fact(Skip = "pending: T813")]
        public void TheAskNamesBothYears() { }
    }

    // AC2 — the catalog year, give or take one
    public sealed class ScenarioTheCatalogYear
    {
        [Fact(Skip = "pending: T813")]
        public void NoFlag() { }
    }

    // AC3 — a year in the title or album
    public sealed class ScenarioAYearInTheTitleOrAlbum
    {
        [Fact(Skip = "pending: T813")]
        public void NoFlag() { }
    }

    // AC4 — a year from a fact or the owner's message
    public sealed class ScenarioAYearFromAFactOrTheOwner
    {
        [Fact(Skip = "pending: T813")]
        public void NoFlag() { }
    }

    // AC5 — the current local year
    public sealed class ScenarioTheCurrentYear
    {
        [Fact(Skip = "pending: T813")]
        public void NoFlag() { }
    }

    // AC6 — the crossing track's year
    public sealed class ScenarioTheCrossingTrack
    {
        [Fact(Skip = "pending: T813")]
        public void NoFlag() { }
    }

    // AC7 — spelled-out years
    public sealed class ScenarioSpelledOut
    {
        [Fact(Skip = "pending: T813")]
        public void TheyAreReadAsYears() { }
    }

    // AC8 — the list
    public sealed class ScenarioTheList
    {
        [Fact(Skip = "pending: T813")]
        public void ItIsListedForDjLinesOnByDefault() { }
    }

    // Sad path
    // AC9 — a decade
    public sealed class ScenarioADecade
    {
        [Fact(Skip = "pending: T813")]
        public void NoFlag() { }
    }

    // Sad path
    // AC10 — no track, or a track with no year
    public sealed class ScenarioNoTrackYear
    {
        [Fact(Skip = "pending: T813")]
        public void NoFlag() { }
    }
}
