namespace GenWave.Core.TalkRules;

/// <summary>One entry on the overused-words list: tidied text, and whether it ships with the station or the owner added it.</summary>
public sealed record TalkWordEntry(string Text, bool Shipped);
