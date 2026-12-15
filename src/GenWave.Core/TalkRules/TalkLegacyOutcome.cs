namespace GenWave.Core.TalkRules;

/// <summary>
/// What the old talk path did with a reply, kept in <c>legacy_outcome</c> on shadow rows (read-only history since T809). The
/// rules flows still use these names inside, mapped to <see cref="TalkOutcome"/> before anything is stored.
/// </summary>
public enum TalkLegacyOutcome
{
    Passed,
    Trimmed,
    ReAsked,
    Template,
    Dropped,
}
