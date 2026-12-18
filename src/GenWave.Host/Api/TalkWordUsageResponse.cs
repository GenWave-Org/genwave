namespace GenWave.Host.Api;

/// <summary>How often an entry aired in the last 7 days, as <c>GET /api/talk-words/usage</c> serves it.</summary>
public sealed record TalkWordUsageResponse(
    string Entry,
    int LinesWithEntry,
    int LinesChecked,
    int Djs,
    IReadOnlyList<TalkWordExampleDto> Examples);
