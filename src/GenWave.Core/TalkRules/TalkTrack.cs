namespace GenWave.Core.TalkRules;

/// <summary>
/// A track the talk is about. <paramref name="Title"/> is null when only a crossing track is known (no current track).
/// <paramref name="Crossing"/> is the track being crossed into or out of, if any.
/// <paramref name="OriginalYear"/> is the year of the first release (from MusicBrainz), when the catalog has one; the catalog <paramref name="Year"/> is often a reissue year.
/// </summary>
public sealed record TalkTrack(string? Title, string Artist, string? Album, int? Year, TalkTrack? Crossing, int? OriginalYear = null);
