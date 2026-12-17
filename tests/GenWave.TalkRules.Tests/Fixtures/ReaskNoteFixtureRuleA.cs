using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

public sealed class ReaskNoteFixtureRuleA : ReaskNoteFixtureRule
{
    public override string Id => "fixture-reask-a";

    protected override string? Note => "First.";
}
