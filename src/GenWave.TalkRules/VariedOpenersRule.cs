using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>
/// Varied openers (F220.31, gh-#1028). Shaping and judging, both pure over <see cref="TalkSnapshot.Openers"/>. An opener is the line's first
/// two words (<see cref="TalkOpener"/>). A usual opener, one the DJ starts at least
/// <see cref="TalkOpeners.UsualMinimumPercent"/>% of a week's lines with, is never flagged and never listed: a signature greeting is fine.
/// An unusual opener is flagged when it already opens 2 of the DJ's last 4 lines this shift.
/// A re-asked line (attempt 2) is never flagged. A snapshot with no opener inputs (every row before this rule) or too few lines to know the DJ's habits gives no verdict and no note.
/// </summary>
public sealed class VariedOpenersRule : IShapingTalkRule, IJudgingTalkRule
{
    public string Id => TalkOpeners.RuleId;

    public TalkKinds CanCover => TalkKinds.DjLine;

    public TalkKinds OnByDefault => TalkKinds.DjLine;

    public TalkRuleDescription Describe() => new(
        "Varied openers",
        $"Flags a line that starts with the same two words as 2 of the DJ's last 4 lines this shift, and tells the DJ not to open with them again. The DJ's usual openers, the ones they start at least {TalkOpeners.UsualMinimumPercent}% of the week's lines with, such as a signature greeting, are always fine. A DJ with fewer than 20 lines in the 7 days before this shift is not checked. A line that is re-asked is never flagged, and the prompt leaves out the DJ's own lines that start with a repeating opener.",
        "The same few opening words, line after line, sound like a tic.",
        "The DJ opened three lines in a row with \"Ah, 2026\", so the third is flagged.");

    public ValueTask<RuleShaping?> ShapeAsync(TalkSnapshot before, CancellationToken ct)
    {
        var repeating = RepeatingUnusual(before);
        return ValueTask.FromResult<RuleShaping?>(
            repeating.Count == 0 ? null : new RuleShaping($"Don't start with: {string.Join(", ", repeating)}", null));
    }

    public RuleFlag? Judge(TalkSnapshot after)
    {
        // F220.31 amended 12-07: only a first attempt is flagged, so a DJ stuck on an opener never falls back to template copy.
        if (after.Attempt > 1)
            return null;

        var repeating = RepeatingUnusual(after);
        var opener = after.Lines.FirstOrDefault() is { } line ? TalkOpener.Of(line.Text) : null;
        return opener is not null && repeating.Contains(opener, StringComparer.Ordinal)
            ? new RuleFlag(
                "The line starts with the same two words as the DJ's last few lines.",
                $"Start the line differently, not with \"{opener}\".",
                opener)
            : null;
    }

    private static IReadOnlyList<string> RepeatingUnusual(TalkSnapshot snapshot) =>
        snapshot.Openers?.RepeatingUnusual() ?? [];
}
