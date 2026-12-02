using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

namespace GenWave.Host.Tests.Fakes;

/// <summary>Answers a fixed <see cref="AdSpotStateCounts"/> (gh-#695); null by default, the "could not be read" answer.</summary>
public sealed class FakeAdSpotStateCounter(AdSpotStateCounts? counts = null) : IAdSpotStateCounter
{
    public Task<AdSpotStateCounts?> CountByStateAsync(CancellationToken ct) => Task.FromResult(counts);
}
