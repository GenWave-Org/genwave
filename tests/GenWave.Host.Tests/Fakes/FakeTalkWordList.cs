using GenWave.Core.TalkRules;

namespace GenWave.Host.Tests.Fakes;

/// <summary>
/// An <see cref="ITalkWordList"/> that answers from the number of the read, so a spec can tell one read from two:
/// a list that differs on each read, or one that throws.
/// </summary>
sealed class FakeTalkWordList(Func<int, TalkList<string>> answer) : ITalkWordList
{
    int reads;

    /// <summary>How many times the list was read.</summary>
    public int Reads => Volatile.Read(ref reads);

    public Task<TalkList<string>> ReadAsync(CancellationToken ct) =>
        Task.FromResult(answer(Interlocked.Increment(ref reads)));
}
