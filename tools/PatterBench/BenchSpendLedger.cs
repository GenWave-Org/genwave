namespace GenWave.PatterBench;

using GenWave.Core.Abstractions;

/// <summary>The per-shift quirk spends of one bench run, kept in memory; the whole run is one shift.</summary>
internal sealed class BenchSpendLedger : IQuirkSpendLedger
{
    private readonly Dictionary<(long PersonaId, string Content), int> spends = [];

    public Task<int> CountSpendsAsync(long personaId, string content, CancellationToken ct) =>
        Task.FromResult(spends.GetValueOrDefault((personaId, content)));

    public Task RecordSpendAsync(long personaId, string content, CancellationToken ct)
    {
        spends[(personaId, content)] = spends.GetValueOrDefault((personaId, content)) + 1;
        return Task.CompletedTask;
    }
}
