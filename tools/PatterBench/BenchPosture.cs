namespace GenWave.PatterBench;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

/// <summary>The default audience posture, which is all the snapshot reads from it.</summary>
internal sealed class BenchPosture : IAudiencePostureProvider
{
    public AudiencePosture Current => AudiencePosture.Everyone;
}
