using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>
/// Varied openers (F220.31, gh-#1028). Shaping and judging, both pure over <see cref="TalkSnapshot.Openers"/>. An opener is the line's first
/// two words (<see cref="TalkOpener"/>). A usual opener, one the DJ starts at least 5% of a week's lines with, is never flagged and never
/// listed: a signature greeting is fine. An unusual opener is flagged when it already opens 2 of the DJ's last 4 lines this shift.
/// A snapshot with no opener inputs (every row before this rule) or too few lines to know the DJ's habits gives no verdict and no note.
/// </summary>
public sealed class VariedOpenersRule : IShapingTalkRule, IJudgingTalkRule
{
    /// <summary>How many of the last 4 lines an unusual opener must already open before it is a repeat (3 of the last 5, counting this line).</summary>
    private const int RepeatsAlready = 2;

    public string Id => "varied-openers";

    public TalkKinds CanCover => TalkKinds.DjLine;

    public TalkKinds OnByDefault => TalkKinds.DjLine;

    public TalkRuleDescription Describe() => new(
        "Varied openers",
        "Flags a line that starts with the same two words as 2 of the DJ's last 4 lines this shift, and tells the DJ not to open with them again. The DJ's usual openers, the ones they start at least 5% of the week's lines with, such as a signature greeting, are always fine. A DJ with fewer than 20 lines in the 7 days before this shift is not checked.",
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
        var repeating = RepeatingUnusual(after);
        var opener = after.Lines.FirstOrDefault() is { } line ? TalkOpener.Of(line.Text) : null;
        return opener is not null && repeating.Contains(opener, StringComparer.Ordinal)
            ? new RuleFlag(
                "The line starts with the same two words as the DJ's last few lines.",
                $"Start the line differently, not with \"{opener}\".",
                opener)
            : null;
    }

    /// <summary>The unusual openers already opening at least <see cref="RepeatsAlready"/> of the recent lines, in order of first appearance.</summary>
    private static List<string> RepeatingUnusual(TalkSnapshot snapshot) =>
        snapshot.Openers is { TooFewLines: false } openers
            ? openers.Recent
                .Where(opener => !openers.Usual.Contains(opener, StringComparer.Ordinal))
                .GroupBy(opener => opener, StringComparer.Ordinal)
                .Where(group => group.Count() >= RepeatsAlready)
                .Select(group => group.Key)
                .ToList()
            : [];
}
