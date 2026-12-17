namespace GenWave.Core.TalkRules;

/// <summary>
/// A rule that adds one line to the second try's prompt (F221.8). Pure: the same snapshot in gives the same note out.
/// </summary>
public interface IReaskNoteTalkRule : ITalkRule
{
    /// <summary>The note for the second try. <paramref name="first"/> is the first try's snapshot; null means nothing to add.</summary>
    string? ReaskNote(TalkSnapshot first);
}
