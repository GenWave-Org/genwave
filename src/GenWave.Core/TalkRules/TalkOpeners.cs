namespace GenWave.Core.TalkRules;

/// <summary>
/// The opener inputs a rule reads off the snapshot (F220.33); each is an opener as <see cref="TalkOpener.Of"/> spells it.
/// </summary>
/// <param name="Usual">The DJ's usual openers: those starting at least 5% of their accepted, non-fallback lines in the 7 days
/// before the shift started. Empty when <paramref name="TooFewLines"/>.</param>
/// <param name="Recent">The openers of the DJ's last 4 accepted, non-fallback lines in this shift (the last 60 minutes when the
/// break has no shift), newest first. A line with no opener (one word) adds nothing, so this may hold fewer than 4.</param>
/// <param name="TooFewLines">True when the usual-openers window held fewer than 20 lines, so a rule built on them abstains.</param>
public sealed record TalkOpeners(TalkList<string> Usual, TalkList<string> Recent, bool TooFewLines);
