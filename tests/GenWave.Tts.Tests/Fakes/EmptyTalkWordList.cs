using GenWave.Core.TalkRules;

namespace GenWave.Tts.Tests.Fakes;

/// <summary>An overused-words list with no entries, so no rule flags a word and no second try names any.</summary>
sealed class EmptyTalkWordList : ITalkWordList
{
    public Task<TalkList<string>> ReadAsync(CancellationToken ct) => Task.FromResult(TalkList<string>.Empty);
}
