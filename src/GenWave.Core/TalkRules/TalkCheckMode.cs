namespace GenWave.Core.TalkRules;

/// <summary>
/// Whether the rules only watched (shadow) or decided. New rows are always <see cref="Rules"/>: the shadow mode left with
/// the old talk path (T809), and its rows stay in <c>station.talk_check</c> as read-only history.
/// </summary>
public enum TalkCheckMode
{
    Shadow,
    Rules,
}
