using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.Logging;
using Microsoft.Extensions.Logging;

namespace GenWave.Ads;

/// <summary>
/// gh-#767 — the one "retire a spot and take it off the air" path, shared by the operator's
/// <c>POST /api/ads/{id}/retire</c> and <see cref="AdSpotWorker"/>'s refresh-retire. Runs the guarded
/// <see cref="IAdSpotStore.RetireAsync"/> and, when it applied and the retired row names rendered
/// media, flips that <c>library.media</c> row ineligible so the ad picker stops choosing it at once.
///
/// <para>
/// The transition has already committed by the time the flip runs, so neither a
/// <see langword="false"/> flip (row not found) nor a thrown one ever fails the retire: both log
/// Warning and leave the row for a later reconcile. Cancellation still propagates.
/// </para>
///
/// <para>Built by each caller from its own dependencies (no DI registration of its own).</para>
/// </summary>
public sealed class AdSpotRetirer(IAdSpotStore spotStore, IAuthoredCatalogWriter catalogWriter, ILogger logger)
{
    public async Task<AdSpotTransitionOutcome> RetireAsync(long spotId, string expectedVersion, CancellationToken ct)
    {
        var outcome = await spotStore.RetireAsync(spotId, expectedVersion, ct);
        if (outcome is { Result: AdSpotWriteResult.Updated, Spot: { MediaId: { } mediaId } spot })
            await TakeOffAirAsync(spot.Id, spot.SponsorName, mediaId, ct);
        return outcome;
    }

    async Task TakeOffAirAsync(long spotId, string sponsorName, long mediaId, CancellationToken ct)
    {
        try
        {
            if (!await catalogWriter.SetEligibleAsync(mediaId, eligible: false, ct))
                logger.LogWarning(
                    "Ad spot {Id} ({Sponsor}) retire could not flip media row {MediaId} ineligible: row not found",
                    spotId, LogSanitize.Strip(sponsorName), mediaId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex,
                "Ad spot {Id} ({Sponsor}) retire could not flip media row {MediaId} ineligible",
                spotId, LogSanitize.Strip(sponsorName), mediaId);
        }
    }
}
