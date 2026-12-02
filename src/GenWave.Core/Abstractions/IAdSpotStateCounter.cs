using GenWave.Core.Domain;

namespace GenWave.Core.Abstractions;

/// <summary>
/// How many ad spots sit in each working state (gh-#695) — the dashboard's Ads tile. Retired spots are not counted.
/// </summary>
public interface IAdSpotStateCounter
{
    /// <summary>The counts, or <see langword="null"/> when the station database could not be read (unknown, never zero).</summary>
    Task<AdSpotStateCounts?> CountByStateAsync(CancellationToken ct);
}
