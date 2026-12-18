using GenWave.Core.TalkRules;
using GenWave.Tts;

namespace GenWave.TalkRules;

/// <summary>
/// Counts how often an entry aired in the last 7 days (F221.16). It reads the check log a keyset page at a time, as the replay does,
/// and matches with <see cref="TalkWordMatcher"/>, so its count is the rule's own. A row counts when it was accepted, has cleaned text,
/// is a DJ line or a chat, and is not a preview; a second try that aired counts too. One row is one line, a chat included.
/// <para>The DJs are the different speakers whose own line held the entry; a line whose speaker cannot be told adds none.
/// The examples are each row's first line holding the entry, kept to the 3 newest.</para>
/// </summary>
public sealed class TalkWordUsageCounter(ITalkCheckStore store, TimeProvider time) : ITalkWordUsage
{
    private const int PageSize = ITalkCheckStore.MaxPageSize;
    private const int MaxExamples = 3;
    private static readonly TimeSpan Window = TimeSpan.FromDays(7);
    private static readonly TalkKinds Covered = TalkKinds.DjLine | TalkKinds.Chat;

    public async Task<TalkWordUsage> UsageAsync(string entry, CancellationToken ct)
    {
        if (TalkWordEntries.TooLongToTidy(entry))
        {
            return TalkWordUsage.Refused(string.Empty, TalkWordEntries.TooLongReason);
        }

        var tidy = TalkWordEntries.Tidy(entry);
        if (tidy.Length == 0)
        {
            return TalkWordUsage.Refused(tidy, "Type a word or phrase to see how often it aired.");
        }

        var since = time.GetUtcNow() - Window;
        var linesChecked = 0;
        var linesWithEntry = 0;
        var djs = new HashSet<long>();
        var newest = new List<(TalkCheckEntry Row, TalkWordExample Example)>(MaxExamples + 1);

        long afterId = 0;
        while (true)
        {
            var page = await store.ReadPageAsync(since, afterId, PageSize, ct);
            if (page.Count == 0)
            {
                break;
            }

            foreach (var row in page.Where(Airs))
            {
                linesChecked++;
                var snapshot = row.Record.Snapshot;
                if (TalkWordMatcher.Find(snapshot, [tidy]).Count == 0)
                {
                    continue;
                }

                linesWithEntry++;
                var holding = TalkWordMatcher.LinesHolding(snapshot, tidy).ToList();
                foreach (var line in holding)
                {
                    if (TalkLineSpeaker.Of(snapshot, line) is { } speaker)
                    {
                        djs.Add(speaker.PersonaId);
                    }
                }

                KeepIfNewest(newest, row, ExampleOf(snapshot, holding[0]));
            }

            afterId = page[^1].Id;
        }

        return TalkWordUsage.Counted(tidy, linesWithEntry, linesChecked, djs.Count, newest.Select(kept => kept.Example));
    }

    private static bool Airs(TalkCheckEntry row) =>
        row.Record is { Outcome: TalkOutcome.Accepted, Cleaned: not null, Snapshot: { Preview: false } snapshot }
        && (Covered & snapshot.Kind) != TalkKinds.None;

    private static TalkWordExample ExampleOf(TalkSnapshot snapshot, TalkLine line) =>
        new(SoundTags.Strip(line.Text), TalkLineSpeaker.Of(snapshot, line)?.Name ?? line.Speaker);

    /// <summary>Keeps at most <see cref="MaxExamples"/> rows, newest first: by time written, then by id.</summary>
    private static void KeepIfNewest(List<(TalkCheckEntry Row, TalkWordExample Example)> newest, TalkCheckEntry row, TalkWordExample example)
    {
        var at = newest.FindIndex(kept => (row.CheckedAt, row.Id).CompareTo((kept.Row.CheckedAt, kept.Row.Id)) > 0);
        newest.Insert(at < 0 ? newest.Count : at, (row, example));
        if (newest.Count > MaxExamples)
        {
            newest.RemoveAt(MaxExamples);
        }
    }
}
