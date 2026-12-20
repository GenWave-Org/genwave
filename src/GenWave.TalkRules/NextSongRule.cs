using System.Text.RegularExpressions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>
/// Leaves the next song to the intro (gh-#1196). A back-announce is only told the track that just played, so anything it says about the next song is made up,
/// and the next lead-in names the real one moments later. Shaping: a back-announce is asked not to say what plays next. Judging: every attempt of a back-announce
/// (a preview too, as <c>years-belong</c> does: it is a truth rule) is flagged when it teases what is next. The track's own title, artist or album is left alone, so a
/// real title like "Coming Up You" never trips it. A stored title often carries a version suffix ("Coming Up You (2016 Remaster)", "Song - 2011 Remaster"),
/// so each name is also matched with trailing "( ... )" and "[ ... ]" parts trimmed, and everything from the first spaced dash (" - " or " – ") on. After an exempt match the scan resumes one character in, so a title cannot swallow the start of a real tease. Pure over the snapshot, no memo.
/// </summary>
public sealed partial class NextSongRule : IShapingTalkRule, IJudgingTalkRule
{
    public string Id => "next-song";

    public TalkKinds CanCover => TalkKinds.DjLine;

    public TalkKinds OnByDefault => TalkKinds.DjLine;

    // Tuned on a week of aired back-announces (gh-#1196): word-bounded tease phrases, "coming up" only when a noun phrase follows.
    [GeneratedRegex(
        @"\b(?:next up|up next|coming up next|incoming next|coming up(?=[\s,:;.!-]+(?:we|it's|is|a|an|some|something|the|you)\b)|next,? (?:we|we're|we've|it's|is|let's|a|an|some|something|on)\b|stay tuned for|after this(?:,| one)|on deck)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 200)]
    private static partial Regex NextTease();

    // A trailing "(...)" or "[...]" part, or everything from the first spaced dash on.
    [GeneratedRegex(@"\s*(?:\([^()]*\)|\[[^\[\]]*\])\s*$|\s+[-\u2013]\s+.*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex VersionSuffix();

    public TalkRuleDescription Describe() => new(
        "Leaves the next song to the intro",
        "A line after a song is asked not to say what plays next, and a line that does is flagged. The writer is only told the song that just played, so anything it says about the next one is made up, and the next intro names the real one moments later. A song's own title is left alone.",
        "Naming a song that never plays tells listeners something untrue.",
        "Pearl Jam just played, and the line says \"Next up, The White Stripes\" when Manowar plays next.");

    public ValueTask<RuleShaping?> ShapeAsync(TalkSnapshot before, CancellationToken ct) =>
        ValueTask.FromResult<RuleShaping?>(IsBackAnnounce(before)
            ? new RuleShaping("Don't say what plays next or name another song. The next intro does that.", null)
            : null);

    public RuleFlag? Judge(TalkSnapshot after)
    {
        if (!IsBackAnnounce(after))
            return null;

        var text = RuleText.Of(after);
        var names = NameSpans(text, after.Track);
        // After an exempt match the scan resumes one character in, so a name cannot swallow the start of a real tease ("Next Up next, ...").
        var match = NextTease().Match(text);
        while (match.Success)
        {
            var start = match.Index;
            var end = match.Index + match.Length;
            if (!names.Any(span => span.Start <= start && end <= span.End))
            {
                return new RuleFlag(
                    "The line says what plays next, which the writer was not told.",
                    "Write the line again without saying what plays next.",
                    match.Value);
            }

            match = NextTease().Match(text, start + 1);
        }

        return null;
    }

    // A tease phrase is left alone only when it sits wholly inside one whole-word mention of the track's title, artist or album ("Coming Up You").
    // Nothing is cut out of the text, so a short title like "Up" cannot hide a tease and no lookahead can bridge a gap.
    private static List<(int Start, int End)> NameSpans(string text, TalkTrack? track)
    {
        var spans = new List<(int Start, int End)>();
        foreach (var name in new[] { track?.Title, track?.Artist, track?.Album }.SelectMany(MentionNames).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var pattern = $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name.Trim())}(?![\p{{L}}\p{{N}}])";
            foreach (Match mention in Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)))
                spans.Add((mention.Index, mention.Index + mention.Length));
        }

        return spans;
    }

    // The full name, then shorter ones: each pass trims the trailing "( ... )" / "[ ... ]" part, or cuts everything from the first spaced dash on,
    // so "Song - Live (Remaster)" goes straight to "Song". A trimmed name that turns blank is skipped.
    private static IEnumerable<string> MentionNames(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            yield break;

        var current = name.Trim();
        yield return current;
        while (true)
        {
            var trimmed = VersionSuffix().Replace(current, string.Empty, 1).Trim();
            if (trimmed.Length == 0 || trimmed == current)
                yield break;

            yield return trimmed;
            current = trimmed;
        }
    }

    private static bool IsBackAnnounce(TalkSnapshot snapshot) =>
        snapshot.Kind == TalkKinds.DjLine && snapshot.SegmentKind == nameof(SegmentKind.BackAnnounce);
}
