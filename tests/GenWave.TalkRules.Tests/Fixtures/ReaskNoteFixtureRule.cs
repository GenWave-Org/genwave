using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

/// <summary>A rule that offers a fixed second-try note. Concrete rules are the rule scan's to find, so each fact picks from the subclasses.</summary>
public abstract class ReaskNoteFixtureRule : IReaskNoteTalkRule
{
    public abstract string Id { get; }

    protected abstract string? Note { get; }

    public virtual TalkKinds CanCover => TalkKinds.DjLine;

    public virtual TalkKinds OnByDefault => TalkKinds.DjLine;

    public TalkRuleDescription Describe() => new(
        "Fixture second-try note",
        "Offers a fixed second-try note.",
        "A fixture for the rule book facts.",
        "Any line.");

    public string? ReaskNote(TalkSnapshot first) => Note;
}
