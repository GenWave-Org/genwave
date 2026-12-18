namespace GenWave.Core.TalkRules;

/// <summary>How a remove ended.</summary>
public enum TalkWordRemoveResult
{
    /// <summary>The entry is off the list now.</summary>
    Removed,

    /// <summary>The entry was not on the list; nothing was stored.</summary>
    NotOnTheList,
}
