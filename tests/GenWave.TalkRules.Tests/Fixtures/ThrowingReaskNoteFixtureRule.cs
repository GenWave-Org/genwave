using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

/// <summary>A rule whose second-try note always throws.</summary>
public sealed class ThrowingReaskNoteFixtureRule : IReaskNoteTalkRule
{
    public string Id => "fixture-note-throws";

    public TalkKinds CanCover => TalkKinds.DjLine;

    public TalkKinds OnByDefault => TalkKinds.DjLine;

    public TalkRuleDescription Describe() => new(
        "Fixture throwing note",
        "Always throws when asked for a note.",
        "A fixture for the rule book facts.",
        "Any line.");

    public string? ReaskNote(TalkSnapshot first) => throw new InvalidOperationException("fixture failure");
}
