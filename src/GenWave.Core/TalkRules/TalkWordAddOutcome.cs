namespace GenWave.Core.TalkRules;

/// <summary>How an add ended.</summary>
public enum TalkWordAddOutcome
{
    /// <summary>The entry is on the list now: added, or a removed shipped entry put back.</summary>
    Added,

    /// <summary>The entry was already on the list; nothing was stored.</summary>
    AlreadyThere,

    /// <summary>The entry was not valid; see <see cref="TalkWordAddResult.Reason"/>.</summary>
    Refused,
}
