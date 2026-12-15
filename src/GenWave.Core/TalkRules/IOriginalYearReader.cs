namespace GenWave.Core.TalkRules;

/// <summary>
/// Reads a track's original release year (gh-#1172). The catalog <c>year</c> is often a reissue year; the original year is looked up
/// from MusicBrainz in the background. Pure input for the talk rules: the judge never calls it.
/// </summary>
public interface IOriginalYearReader
{
    /// <summary>
    /// The original release year of the track with <paramref name="mediaId"/>, or null when none is stored, the id is not a
    /// catalog id, or the track is unknown.
    /// </summary>
    Task<int?> ReadOriginalYearAsync(string mediaId, CancellationToken ct);
}
