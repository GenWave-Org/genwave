namespace GenWave.Tts;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

/// <summary>
/// The active persona's card, read at most once per <see cref="StalenessBound"/> (gh-#482). The three
/// render-time views (<see cref="ActivePersonaCorrectionsCache"/>, <see cref="ActivePersonaPronunciationRulesCache"/>,
/// <see cref="ActivePersonaPaceCache"/>) are projections of this one snapshot. Before, each polled the card on its
/// own: three database reads per window, and a persona flip landing between them could render one DJ's corrections
/// at another DJ's pace.
///
/// <para>
/// Why a TTL and not a change subscription: <c>Station:Persona:ActiveId</c> lives in the Host's options, invisible
/// from this project; <see cref="IActivePersonaAccessor"/> is the seam, so a bounded poll is the honest mechanism.
/// An activate, deactivate or card edit reaches renders within <see cref="StalenessBound"/>, never instantly.
/// </para>
/// </summary>
public sealed class ActivePersonaCardCache(IActivePersonaAccessor personaAccessor, TimeProvider timeProvider)
{
    public static readonly TimeSpan StalenessBound = TimeSpan.FromSeconds(30);

    readonly SemaphoreSlim refreshGate = new(1, 1);

    // Mutated only inside refreshGate. DateTimeOffset can't be volatile, so it is never read outside the gate.
    DateTimeOffset lastRefreshedAt = DateTimeOffset.MinValue;

    // A fresh instance per refresh, swapped by one reference assignment: the views memoise their projection on this
    // reference, so "same snapshot" means "same read".
    volatile Snapshot snapshot = new(null);

    /// <summary>The card from the latest read; a <see langword="null"/> card = no active persona (or none read yet).</summary>
    public Snapshot Current => snapshot;

    /// <summary>
    /// Re-reads the card when the last read is <see cref="StalenessBound"/> old. Every caller (a singleton shared by
    /// every concurrent render) takes the gate and re-checks inside it, so concurrent callers cause one read.
    /// </summary>
    public async Task RefreshIfStaleAsync(CancellationToken ct)
    {
        await refreshGate.WaitAsync(ct);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (now - lastRefreshedAt < StalenessBound)
                return;

            snapshot = new Snapshot(await personaAccessor.ResolveCardAsync(ct));
            lastRefreshedAt = now;
        }
        finally
        {
            refreshGate.Release();
        }
    }

    /// <summary>One read of the active card. A reference type on purpose: identity marks the read.</summary>
    public sealed class Snapshot(PersonaCard? card)
    {
        public PersonaCard? Card { get; } = card;
    }
}

/// <summary>
/// A value derived from one <see cref="ActivePersonaCardCache.Snapshot"/>, recomputed only when the snapshot changes.
/// The pair is swapped by one reference assignment, so a reader never pairs a value with another read's card. Two
/// racing readers may both compute; the results are equal, so the last write wins harmlessly.
/// </summary>
sealed class CardProjection<T>(ActivePersonaCardCache source, Func<PersonaCard?, T> project)
{
    volatile Entry? entry;

    public ActivePersonaCardCache Source => source;

    public T Value
    {
        get
        {
            var current = source.Current;
            var cached = entry;
            if (cached is not null && ReferenceEquals(cached.From, current))
                return cached.Value;

            var fresh = new Entry(current, project(current.Card));
            entry = fresh;
            return fresh.Value;
        }
    }

    sealed record Entry(ActivePersonaCardCache.Snapshot From, T Value);
}
