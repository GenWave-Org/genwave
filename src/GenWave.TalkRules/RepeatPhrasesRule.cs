using GenWave.Core;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.Tts;

namespace GenWave.TalkRules;

/// <summary>
/// No repeated phrases. Judges each line against its own speaker's recent lines with <see cref="RepetitionCheck"/>'s shared run,
/// as <c>LlmCopyWriter.FindRepeats</c> (DJ line) and <c>CrosstalkLineMemory.FindRepeats</c> (chat) do today.
/// <list type="bullet">
/// <item>Recent lines: the speaker's newest rows (<see cref="LlmCopyWriter.RepetitionWindow"/> for a DJ line,
/// <see cref="CrosstalkLineMemory.Window"/> for a chat), then the template (fallback) rows dropped.</item>
/// <item>On a DJ line, card phrases (tagline spans and raw quirk rule texts) are always skipped, as allowed phrases. A repeated quirk phrase is never flagged here (PLAN T784).</item>
/// <item>In a chat no card phrase is skipped, matching <c>CrosstalkLineMemory.FindRepeats</c>, which passes no allowed phrases: chats have no
/// tagline limiter, so a speaker repeating their own tagline across recent chats is flagged, as today (Dean 2026-11-23).</item>
/// <item>On a DJ line a repeated run that holds the DJ's whole name or the station's name is a sign-in, not a repeat, and a DJ line is judged on its
/// first attempt only, so a repeat alone never sends a re-asked line to template copy (F220.35, gh-#1146). A chat is judged as before.</item>
/// <item>The spent-quirk and over-quota halves of the quirk checks belong to <c>catchphrase-limits</c>, not here.</item>
/// <item>A preview render is never judged: the repeat check runs on air only.</item>
/// </list>
/// <see cref="RepetitionCheck"/> merges a tic glued to a sign-in into one run ("Sunrise Sal here, ladies and gents we've just started"); that whole run
/// holds the name and is exempt, by F220.35's wording.
/// The shaping half (T796) offers a DJ line's writer the speaker's newest <see cref="LlmPromptBuilder.RecentLinesInPrompt"/> lines, templates
/// included, as <see cref="LlmPromptBuilder.BuildRecentLinesBlock"/> builds them for the prompt too. A preview gets the block as well
/// (F218.37). A chat prompt has no such block today, so a chat gets no note. The "Said lately" skip list is not here: it comes from the
/// tagline ledger and the quirks picked, so it belongs to <c>catchphrase-limits</c>, and this rule never reads that rule's memo.
/// A DJ the prompt offers no recent lines (<see cref="TalkSnapshot.ShowsRecentLines"/> false) gets no block.
/// The block shows each line without its sign-in (F222.5): a sentence holding the DJ's whole name goes, and so does a first sentence that opens with one
/// of the DJ's usual openers (short: all of it; longer: just the two opener words); a line left empty is skipped and the next row fills its place, so the block holds up to <see cref="LlmPromptBuilder.RecentLinesInPrompt"/>
/// lines. The judges still see the whole lines.
/// The block leaves out lines whose opener is in <see cref="TalkSnapshot.HiddenOpeners"/> (F220.31, 12-07); the judge half still sees every line.
/// </summary>
public sealed class RepeatPhrasesRule(IRepetitionCheck sharedRun) : IJudgingTalkRule, IShapingTalkRule
{
    public string Id => "repeat-phrases";

    public TalkKinds CanCover => TalkKinds.DjLine | TalkKinds.Chat;

    public TalkKinds OnByDefault => TalkKinds.DjLine | TalkKinds.Chat;

    public TalkRuleDescription Describe() => new(
        "No repeated phrases",
        $"Flags a line that repeats a run of {RepetitionCheck.MinRunWords} or more words in a row from one of that speaker's last {LlmCopyWriter.RepetitionWindow} lines (a chat looks at their last {CrosstalkLineMemory.Window}). A line that was a stand-in template is not counted, and neither are the track details. On a single-DJ line a repeated run that holds the DJ's name or the station's name (a sign-in like \"Morning GenWave, Sunrise Sal here\") is not counted, the speaker's own catchphrases are skipped too, and only the first try is flagged, so a repeat alone never sends a re-asked line to a stand-in template. In a chat the names and catchphrases are not skipped, and every try is checked.",
        "Hearing the same sentence again and again makes the station sound like a loop.",
        "The speaker said \"that was a really great song\" earlier, and the new line says it again.");

    public ValueTask<RuleShaping?> ShapeAsync(TalkSnapshot before, CancellationToken ct)
    {
        if (before.Kind != TalkKinds.DjLine || !before.ShowsRecentLines || before.Speakers.FirstOrDefault() is not { } speaker)
            return ValueTask.FromResult<RuleShaping?>(null);

        var usual = SignInSpacing.UsualOpeners(before);
        var newest = before.RecentLines
            .Where(row => row.PersonaId == speaker.PersonaId)
            .Select(row => SignInSpacing.WithoutSignIn(row.Text, speaker.Name, usual))
            .OfType<string>() // a line that was only a sign-in is skipped
            .Where(shown => !IsHidden(before, shown)) // F220.31 checks the line as shown
            .Take(LlmPromptBuilder.RecentLinesInPrompt)
            .ToList();
        return ValueTask.FromResult<RuleShaping?>(
            newest.Count == 0 ? null : new RuleShaping(string.Join('\n', LlmPromptBuilder.BuildRecentLinesBlock(newest)), null));
    }

    /// <summary>True when the flow asked for lines opening with this text's opener to be left out of the prompt block (F220.31, 12-07).</summary>
    private static bool IsHidden(TalkSnapshot before, string text) =>
        before.HiddenOpeners is { Count: > 0 } hidden && TalkOpener.Of(text) is { } opener && hidden.Contains(opener, StringComparer.Ordinal);

    public RuleFlag? Judge(TalkSnapshot after)
    {
        if (after.Preview || after.Kind is not (TalkKinds.DjLine or TalkKinds.Chat))
            return null;

        // F220.35, gh-#1146: a re-asked DJ line is never flagged by this rule; a chat keeps judging every attempt.
        if (after.Kind == TalkKinds.DjLine && after.Attempt > 1)
            return null;

        var repeated = after.Lines
            .SelectMany(line => TalkLineSpeaker.Of(after, line) is { } speaker ? RepeatedRuns(after, line, speaker) : [])
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return repeated.Count == 0
            ? null
            : new RuleFlag(
                "The line repeats words the speaker said recently.",
                $"Say something new instead of {string.Join(" and ", repeated.Select(run => $"\"{run}\""))}.",
                string.Join(", ", repeated));
    }

    IEnumerable<string> RepeatedRuns(TalkSnapshot after, TalkLine line, TalkSpeaker speaker)
    {
        var window = after.Kind == TalkKinds.Chat ? CrosstalkLineMemory.Window : LlmCopyWriter.RepetitionWindow;
        var recent = after.RecentLines
            .Where(row => row.PersonaId == speaker.PersonaId)
            .Take(window)
            .Where(row => !row.Fallback)
            .Select(row => row.Text)
            .ToList();
        var track = after.Track;
        var context = new RepetitionContext(
            recent, [], speaker.Name, after.Station.Name,
            track?.Title, track?.Artist, track?.Album, track?.Year,
            track?.Crossing?.Title, track?.Crossing?.Artist,
            AllowedPhrases: after.Kind == TalkKinds.Chat ? [] : [.. speaker.CardPhrases],
            OriginalYear: track?.OriginalYear);
        var phrases = sharedRun.Check(SoundTags.Strip(line.Text), context).Hits.Select(hit => hit.Phrase);
        return after.Kind == TalkKinds.DjLine ? phrases.Where(phrase => !HoldsStationOrDjName(phrase, speaker.Name, after.Station.Name)) : phrases;
    }

    /// <summary>
    /// F220.35: a run is exempt as a sign-in when it holds the speaker's name or the station's name as a whole word sequence. Never one word of a name:
    /// "Captain Flip" must not exempt "flip it over to side two". A blank name never matches. Words are tokenised as the shared check does,
    /// so "GenWave's" and "genwave" agree.
    /// </summary>
    static bool HoldsStationOrDjName(string phrase, string speakerName, string stationName) =>
        WordTokens.ContainsPhrase(phrase, stationName) || WordTokens.ContainsPhrase(phrase, speakerName);
}
