using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

public sealed class NoReaskNoteFixtureRule : ReaskNoteFixtureRule
{
    public override string Id => "fixture-reask-none";

    protected override string? Note => null;
}
