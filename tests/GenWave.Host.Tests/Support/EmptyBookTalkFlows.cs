namespace GenWave.Host.Tests.Support;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Host.Tests.Fakes;
using GenWave.Memory;
using GenWave.TalkRules;
using GenWave.Tts;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Talk flows over an empty rule book, for specs that build a writer by hand: the fixed clean-up and the writer's own checks run,
/// no rule can flag, and the rows go nowhere.
/// </summary>
internal static class EmptyBookTalkFlows
{
    public static DjLineRulesFlow Dj() =>
        new(new DjLineSnapshotSource(new EveryoneAudience(), new TaglineLedger()), EmptyBook(), NoWords(),
            new RecordingTalkCheckLog(), new CapturingEventSink(), NullLogger<DjLineRulesFlow>.Instance);

    public static ChatRulesFlow Chat() =>
        new(new ChatSnapshotSource(new EveryoneAudience()), EmptyBook(), NoWords(),
            new RecordingTalkCheckLog(), new CapturingEventSink(), NullLogger<ChatRulesFlow>.Instance);

    static FakeTalkWordList NoWords() => new(_ => TalkList<string>.Empty);

    static TalkRuleBook EmptyBook() =>
        new([], new InMemoryTalkRuleSwitches(), NullLogger<TalkRuleBook>.Instance);

    sealed class EveryoneAudience : IAudiencePostureProvider
    {
        public AudiencePosture Current => AudiencePosture.Everyone;
    }
}
