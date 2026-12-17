using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

public sealed class ReaskNoteFixtureRuleB : ReaskNoteFixtureRule
{
    public override string Id => "fixture-reask-b";

    protected override string? Note => "Second.";
}
