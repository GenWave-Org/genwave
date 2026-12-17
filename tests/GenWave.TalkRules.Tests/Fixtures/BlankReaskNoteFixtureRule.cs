using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

public sealed class BlankReaskNoteFixtureRule : ReaskNoteFixtureRule
{
    public override string Id => "fixture-reask-blank";

    protected override string? Note => "  ";
}
