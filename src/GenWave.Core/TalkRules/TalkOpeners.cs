namespace GenWave.Core.TalkRules;

/// <summary>
/// The opener inputs a rule reads off the snapshot (F220.33); each is an opener as <see cref="TalkOpener.Of"/> spells it.
/// </summary>
/// <param name="Usual">The DJ's usual openers: those starting at least <see cref="UsualMinimumPercent"/>% of their accepted,
/// non-fallback lines in the 7 days before the shift started. Empty when <paramref name="TooFewLines"/>.</param>
/// <param name="Recent">The openers of the DJ's last 4 accepted, non-fallback lines in this shift (the last 60 minutes when the
/// break has no shift), newest first. A line with no opener (one word) adds nothing, so this may hold fewer than 4.</param>
/// <param name="TooFewLines">True when the usual-openers window held fewer than 20 lines, so a rule built on them abstains.</param>
public sealed record TalkOpeners(TalkList<string> Usual, TalkList<string> Recent, bool TooFewLines)
{
    /// <summary>The varied-openers rule's id; the rule and the DJ-line flow's switch read both use it.</summary>
    public const string RuleId = "varied-openers";

    /// <summary>
    /// The share of the DJ's week an opener must start to be usual. At 5%, an opener on 5.4% of the week's lines counted as a
    /// signature and was never flagged.
    /// </summary>
    public const int UsualMinimumPercent = 10;

    /// <summary>How many of the recent lines an unusual opener must already open before it is a repeat (3 of the last 5, counting the line being written).</summary>
    public const int RepeatsAlready = 2;

    /// <summary>
    /// The unusual openers already opening at least <see cref="RepeatsAlready"/> of the <see cref="Recent"/> lines, in order of first
    /// appearance. Empty when <see cref="TooFewLines"/>. The one definition the varied-openers rule and the DJ-line prompt share.
    /// </summary>
    public IReadOnlyList<string> RepeatingUnusual() =>
        TooFewLines
            ? []
            : Recent
                .Where(opener => !Usual.Contains(opener, StringComparer.Ordinal))
                .GroupBy(opener => opener, StringComparer.Ordinal)
                .Where(group => group.Count() >= RepeatsAlready)
                .Select(group => group.Key)
                .ToList();
}
