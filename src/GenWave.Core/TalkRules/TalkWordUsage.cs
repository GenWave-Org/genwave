namespace GenWave.Core.TalkRules;

/// <summary>
/// How often an entry aired in the last week (F221.16): the tidied entry, the lines that held it, the lines checked, how many different
/// DJs said it, and up to 3 examples, newest first. A refusal carries a plain sentence in <paramref name="Reason"/> and no counts.
/// </summary>
public sealed record TalkWordUsage(
    string Entry,
    int LinesWithEntry,
    int LinesChecked,
    int Djs,
    TalkList<TalkWordExample> Examples,
    string? Reason)
{
    public static TalkWordUsage Counted(string entry, int linesWithEntry, int linesChecked, int djs, IEnumerable<TalkWordExample> examples) =>
        new(entry, linesWithEntry, linesChecked, djs, new TalkList<TalkWordExample>(examples), null);

    public static TalkWordUsage Refused(string entry, string reason) =>
        new(entry, 0, 0, 0, TalkList<TalkWordExample>.Empty, reason);
}
