namespace GenWave.Core.TalkRules;

/// <summary>
/// The owner's door to the overused-words list (F221.10, .14, .15). Unlike <see cref="ITalkWordList"/>, a failed store
/// is never papered over: it reaches the caller, so the page never shows a wrong list as the true one.
/// </summary>
public interface ITalkWordEditor
{
    /// <summary>Every entry on the list, each marked shipped or added, plus the shipped entries the owner removed.</summary>
    Task<TalkWordListing> ReadAsync(CancellationToken ct);

    /// <summary>Adds an entry, or puts back a removed shipped one. The entry is tidied first and must fit the limits.</summary>
    Task<TalkWordAddResult> AddAsync(string text, CancellationToken ct);

    /// <summary>Removes an entry from the list.</summary>
    Task<TalkWordRemoveResult> RemoveAsync(string text, CancellationToken ct);
}
