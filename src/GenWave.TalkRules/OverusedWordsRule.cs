using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>
/// Overused words (F221.1–.8). Flags a first-try DJ line or chat that holds a word or phrase from the list the attempt was judged with
/// (<see cref="TalkSnapshot.ListedWords"/>). A name never counts, and neither does a card phrase on the line of the speaker who owns it
/// (<see cref="TalkWordMatcher"/>). A second try and a preview are not judged. The second try is also told the list, less the entries that are part of a name or held by a speaker's card phrase.
/// </summary>
public sealed class OverusedWordsRule : IJudgingTalkRule, IReaskNoteTalkRule
{
    public string Id => "overused-words";

    public TalkKinds CanCover => TalkKinds.DjLine | TalkKinds.Chat;

    public TalkKinds OnByDefault => TalkKinds.DjLine | TalkKinds.Chat;

    public TalkRuleDescription Describe() => new(
        "Overused words",
        "Flags a line that holds a word or phrase from the station's list of overused words. Capitals and punctuation do not matter, but another form of a word does not count (\"unleashed\" is not \"unleash\"). A word that is part of a track's title, artist or album, a DJ's name or the station's name is not counted anywhere in that talk. A DJ's own catchphrases are not counted when that DJ says them. A line with a listed word is written again once, and the DJ is told which words to avoid. If the second try still uses one, it airs anyway.",
        "Listeners hear words like these as a sign that a machine wrote the line, and they turn up far too often.",
        "The list holds \"timeless\", and the line calls a song a timeless classic.");

    public RuleFlag? Judge(TalkSnapshot after)
    {
        if (after.Preview || after.Attempt > 1 || after.Kind is not (TalkKinds.DjLine or TalkKinds.Chat))
            return null;
        if (after.ListedWords is not { Count: > 0 } listed)
            return null;

        var found = TalkWordMatcher.Find(after, listed);
        if (found.Count == 0)
            return null;

        return new RuleFlag(
            "The line holds a word or phrase the station has marked as overused.",
            $"Write it without {JoinQuoted(found)}.",
            string.Join(", ", found));
    }

    public string? ReaskNote(TalkSnapshot first)
    {
        if (first.ListedWords is not { Count: > 0 } listed)
            return null;

        var left = listed.Where(entry => !IsLeftOutOfNote(first, entry)).ToList();
        return left.Count == 0 ? null : $"Don't use these words or phrases: {string.Join(", ", left)}.";
    }

    // A name or a card phrase of any speaker in the talk: telling a DJ to avoid it would stop them saying it where it is allowed.
    private static bool IsLeftOutOfNote(TalkSnapshot talk, string entry) =>
        TalkWordMatcher.IsPartOfAName(talk, entry) || talk.Speakers.Any(speaker => TalkWordMatcher.IsHeldByCardPhrase(speaker, entry));

    private static string JoinQuoted(IReadOnlyList<string> entries)
    {
        var quoted = entries.Select(entry => $"\"{entry}\"").ToList();
        return quoted.Count == 1 ? quoted[0] : $"{string.Join(", ", quoted.Take(quoted.Count - 1))} or {quoted[^1]}";
    }
}
