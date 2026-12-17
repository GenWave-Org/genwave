using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

public sealed class ChatOnlyReaskNoteFixtureRule : ReaskNoteFixtureRule
{
    public override string Id => "fixture-reask-chat-only";

    public override TalkKinds CanCover => TalkKinds.Chat;

    public override TalkKinds OnByDefault => TalkKinds.Chat;

    protected override string? Note => "Chat only.";
}
