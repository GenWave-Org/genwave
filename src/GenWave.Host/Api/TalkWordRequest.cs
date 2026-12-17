namespace GenWave.Host.Api;

/// <summary>The POST body; <c>Entry</c> is nullable so a body that leaves it out is refused with a reason, not read as empty.</summary>
public sealed record TalkWordRequest(string? Entry);
