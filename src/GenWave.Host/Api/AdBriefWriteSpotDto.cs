namespace GenWave.Host.Api;

/// <summary>
/// The 202 body of <c>POST /api/ad-briefs/{id}/write-spot</c> (gh-#690): the new draft's id. Its script
/// lands when the queued write job finishes.
/// </summary>
public sealed record AdBriefWriteSpotDto(long SpotId);
