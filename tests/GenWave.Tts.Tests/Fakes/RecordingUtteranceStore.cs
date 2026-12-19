namespace GenWave.Tts.Tests.Fakes;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

/// <summary>
/// In-memory <see cref="IUtteranceStore"/> double (STORY-532): remembers every <see cref="NewUtterance"/>
/// handed to <see cref="RecordAsync"/> and answers ids 1, 2, 3, ... in order.
/// </summary>
public sealed class RecordingUtteranceStore : IUtteranceStore
{
    readonly List<NewUtterance> recorded = [];

    public IReadOnlyList<NewUtterance> Recorded => recorded;

    /// <summary>What <see cref="RecentAsync"/> answers, newest first.</summary>
    public List<UtteranceEntry> Seeded { get; } = [];

    /// <summary>Awaited before a row is stored, to model a store that takes time. Null: the row is stored at once.</summary>
    public Func<Task>? BeforeSave { get; set; }

    public async Task<long> RecordAsync(NewUtterance utterance, CancellationToken ct)
    {
        if (BeforeSave is { } wait)
            await wait();
        recorded.Add(utterance);
        return recorded.Count;
    }

    public Task MarkAiredAsync(long id, CancellationToken ct) => Task.CompletedTask;

    /// <summary>The <c>take</c> of every <see cref="RecentAsync"/> call, in order.</summary>
    public List<int> RequestedTakes { get; } = [];

    public Task<IReadOnlyList<UtteranceEntry>> RecentAsync(long personaId, int take, CancellationToken ct)
    {
        RequestedTakes.Add(take);
        return Task.FromResult<IReadOnlyList<UtteranceEntry>>(Seeded.Where(e => e.PersonaId == personaId).Take(take).ToList());
    }

    public Task<IReadOnlyList<UtteranceEntry>> SinceAsync(long personaId, DateTimeOffset since, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<UtteranceEntry>>(
            Seeded.Where(e => e.PersonaId == personaId && e.WrittenAt >= since).OrderByDescending(e => e.WrittenAt).ToList());

    public Task<int> SweepAsync(CancellationToken ct) => Task.FromResult(0);
}
