namespace GenWave.Host.Api;

/// <summary>The list as <c>GET /api/talk-words</c> serves it: every entry on it, and the shipped entries the owner removed.</summary>
public sealed record TalkWordsResponse(IReadOnlyList<TalkWordEntryDto> Entries, IReadOnlyList<string> Removed);
