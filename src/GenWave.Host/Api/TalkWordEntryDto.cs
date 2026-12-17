namespace GenWave.Host.Api;

/// <summary>One entry on the overused-words list, and whether it ships with the station or the owner added it.</summary>
public sealed record TalkWordEntryDto(string Entry, bool Shipped);
