using GenWave.Core.TalkRules;
using Microsoft.Extensions.Logging;

namespace GenWave.TalkRules;

/// <summary>
/// The overused-words list (F221.10): <see cref="ShippedTalkWords.Entries"/> plus the owner's stored changes.
/// As <see cref="ITalkWordList"/> a failed read falls back to the last list read, else the shipped list, logged at Warning
/// (F221.12). As <see cref="ITalkWordEditor"/> nothing falls back: a failure reaches the caller. Adds and removes run one
/// at a time, so two at once cannot pass <see cref="MaxEntries"/>.
/// </summary>
public sealed class TalkWordList(ITalkWordChanges changes, ILogger<TalkWordList> logger) : ITalkWordList, ITalkWordEditor
{
    private const int MaxWords = 5;
    private const int MaxEntries = 100;

    private readonly SemaphoreSlim writeGate = new(1, 1);
    private TalkList<string>? lastRead;

    async Task<TalkList<string>> ITalkWordList.ReadAsync(CancellationToken ct)
    {
        try
        {
            var read = new TalkList<string>((await ReadAsync(ct)).OnTheList.Select(entry => entry.Text));
            lastRead = read;
            return read;
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Could not read the owner's changes to the overused words list; using the last list read, or the shipped one");
            return lastRead ?? ShippedTalkWords.Entries;
        }
    }

    public async Task<TalkWordListing> ReadAsync(CancellationToken ct) =>
        Combine(await changes.GetAllAsync(ct));

    public async Task<TalkWordAddResult> AddAsync(string text, CancellationToken ct)
    {
        if (TalkWordEntries.TooLongToTidy(text))
        {
            return TalkWordAddResult.Refused(string.Empty, TalkWordEntries.TooLongReason);
        }

        var entry = TalkWordEntries.Tidy(text);
        if (Refusal(entry) is { } reason)
        {
            return TalkWordAddResult.Refused(entry, reason);
        }

        await writeGate.WaitAsync(ct);
        try
        {
            var listing = Combine(await changes.GetAllAsync(ct));
            if (listing.OnTheList.Any(listed => listed.Text == entry))
            {
                return TalkWordAddResult.AlreadyThere(entry);
            }

            if (listing.OnTheList.Count >= MaxEntries)
            {
                return TalkWordAddResult.Refused(entry, $"The list is full at {MaxEntries} entries. Remove one first.");
            }

            if (listing.RemovedShipped.Contains(entry))
            {
                await changes.ClearAsync(entry, ct);
            }
            else
            {
                await changes.SetAsync(entry, true, ct);
            }

            return TalkWordAddResult.Added(entry);
        }
        finally
        {
            writeGate.Release();
        }
    }

    public async Task<TalkWordRemoveResult> RemoveAsync(string text, CancellationToken ct)
    {
        if (TalkWordEntries.TooLongToTidy(text))
        {
            return TalkWordRemoveResult.NotOnTheList;
        }

        var entry = TalkWordEntries.Tidy(text);

        await writeGate.WaitAsync(ct);
        try
        {
            var listing = Combine(await changes.GetAllAsync(ct));
            var listed = listing.OnTheList.FirstOrDefault(onTheList => onTheList.Text == entry);
            if (listed is null)
            {
                return TalkWordRemoveResult.NotOnTheList;
            }

            if (listed.Shipped)
            {
                await changes.SetAsync(entry, false, ct);
            }
            else
            {
                await changes.ClearAsync(entry, ct);
            }

            return TalkWordRemoveResult.Removed;
        }
        finally
        {
            writeGate.Release();
        }
    }

    private static string? Refusal(string entry)
    {
        if (entry.Length == 0)
        {
            return "Type a word or phrase to add.";
        }

        if (entry.Split(' ').Length > MaxWords)
        {
            return $"Use {MaxWords} words or fewer.";
        }

        return entry.Length > TalkWordEntries.MaxCharacters ? TalkWordEntries.TooLongReason : null;
    }

    /// <summary>Shipped entries minus the owner's removals, in shipped order, then the owner's additions in alphabetical order.</summary>
    private static TalkWordListing Combine(IReadOnlyDictionary<string, bool> stored)
    {
        var shipped = ShippedTalkWords.Entries;
        var removed = shipped.Where(entry => stored.TryGetValue(entry, out var listed) && !listed).ToArray();
        var added = stored
            .Where(change => change.Value && !shipped.Contains(change.Key))
            .Select(change => change.Key)
            .Order(StringComparer.Ordinal);

        var onTheList = shipped.Except(removed).Select(entry => new TalkWordEntry(entry, Shipped: true))
            .Concat(added.Select(entry => new TalkWordEntry(entry, Shipped: false)));
        return new TalkWordListing(new TalkList<TalkWordEntry>(onTheList), new TalkList<string>(removed));
    }
}
