namespace GenWave.Core.TalkRules;

/// <summary>
/// The shift-stable half of <see cref="TalkOpeners"/> (F220.33): it reads the 7 days before the shift started, so it does not
/// change while the shift runs and a caller may read it once per DJ per shift.
/// </summary>
/// <param name="Usual">The DJ's usual openers, as <see cref="TalkOpeners.Usual"/>. Empty when <paramref name="TooFewLines"/>.</param>
/// <param name="TooFewLines">True when the window held fewer than 20 lines.</param>
public sealed record UsualOpeners(TalkList<string> Usual, bool TooFewLines);
