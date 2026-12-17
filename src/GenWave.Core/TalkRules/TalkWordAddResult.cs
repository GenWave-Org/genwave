namespace GenWave.Core.TalkRules;

/// <summary>The result of adding an entry: the tidied entry, and for a refusal a plain sentence the page can show as it is.</summary>
public sealed record TalkWordAddResult(TalkWordAddOutcome Outcome, string Entry, string? Reason)
{
    public static TalkWordAddResult Added(string entry) => new(TalkWordAddOutcome.Added, entry, null);

    public static TalkWordAddResult AlreadyThere(string entry) => new(TalkWordAddOutcome.AlreadyThere, entry, null);

    public static TalkWordAddResult Refused(string entry, string reason) => new(TalkWordAddOutcome.Refused, entry, reason);
}
