namespace GenWave.Core.TalkRules;

/// <summary>
/// The overused-words list (F221.11), read once per talk and carried on the snapshot (F221.13). Rules judge from the snapshot, never from here.
/// </summary>
public interface ITalkWordList
{
    /// <summary>The list in force now: words and phrases, each already tidied to single-spaced lower-case words.</summary>
    Task<TalkList<string>> ReadAsync(CancellationToken ct);
}
