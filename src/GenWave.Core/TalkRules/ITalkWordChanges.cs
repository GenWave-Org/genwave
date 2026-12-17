namespace GenWave.Core.TalkRules;

/// <summary>
/// The owner's changes to the overused-words list. Only changes are stored; the shipped list is not known here.
/// </summary>
public interface ITalkWordChanges
{
    /// <summary>Every stored change by entry: <c>true</c> = the owner added it, <c>false</c> = the owner removed a shipped entry.</summary>
    ValueTask<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken ct);

    /// <summary>Stores a change for the entry, replacing any earlier one.</summary>
    ValueTask SetAsync(string entry, bool listed, CancellationToken ct);

    /// <summary>Deletes the entry's change, so the shipped list decides again.</summary>
    ValueTask ClearAsync(string entry, CancellationToken ct);
}
