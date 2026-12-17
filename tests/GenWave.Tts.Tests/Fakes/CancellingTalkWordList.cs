using GenWave.Core.TalkRules;

namespace GenWave.Tts.Tests.Fakes;

/// <summary>An overused-words list that, when read, has the caller cancel and then honours the token, as a real store would.</summary>
sealed class CancellingTalkWordList(CancellationTokenSource caller) : ITalkWordList
{
    public Task<TalkList<string>> ReadAsync(CancellationToken ct)
    {
        caller.Cancel();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(TalkList<string>.Empty);
    }
}
