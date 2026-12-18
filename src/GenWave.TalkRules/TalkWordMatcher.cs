using GenWave.Core;
using GenWave.Core.TalkRules;
using GenWave.Tts;

namespace GenWave.TalkRules;

/// <summary>
/// Finds listed words and phrases in a talk (F221.3–.5). Pure: it reads only the snapshot and the entries it is given, so it
/// knows nothing of the attempt, a preview or the switches. Each line is matched alone, so a phrase never spans two lines.
/// An entry does not count when it is part of a name in the talk, or on a line whose own speaker has a card phrase holding it.
/// </summary>
public static class TalkWordMatcher
{
    /// <summary>The entries found in the talk, each once, in the order given.</summary>
    public static IReadOnlyList<string> Find(TalkSnapshot talk, IEnumerable<string> entries) =>
        [.. entries
            .Distinct(StringComparer.Ordinal)
            .Where(entry => LinesHolding(talk, entry).Any())];

    /// <summary>The lines that hold the entry and count: none when the entry is part of a name. The one test <see cref="Find"/> and the usage count share.</summary>
    public static IEnumerable<TalkLine> LinesHolding(TalkSnapshot talk, string entry) =>
        IsPartOfAName(talk, entry) ? [] : talk.Lines.Where(line => Counts(talk, line, entry));

    /// <summary>True when the entry sits inside the track's, the crossing track's, a speaker's or the station's name (F221.4).</summary>
    public static bool IsPartOfAName(TalkSnapshot talk, string entry) =>
        NamesIn(talk).Any(name => WordTokens.ContainsPhrase(name, entry));

    /// <summary>True when one of the speaker's card phrases holds the entry (F221.5).</summary>
    public static bool IsHeldByCardPhrase(TalkSpeaker speaker, string entry) =>
        speaker.CardPhrases.Any(phrase => WordTokens.ContainsPhrase(phrase, entry));

    private static bool Counts(TalkSnapshot talk, TalkLine line, string entry)
    {
        if (!WordTokens.ContainsPhrase(SoundTags.Strip(line.Text), entry))
            return false;

        var speaker = TalkLineSpeaker.Of(talk, line);
        return speaker is null || !IsHeldByCardPhrase(speaker, entry);
    }

    private static IEnumerable<string?> NamesIn(TalkSnapshot talk)
    {
        foreach (var track in new[] { talk.Track, talk.Track?.Crossing })
        {
            yield return track?.Title;
            yield return track?.Artist;
            yield return track?.Album;
        }

        foreach (var speaker in talk.Speakers)
            yield return speaker.Name;
        yield return talk.Station.Name;
    }
}
