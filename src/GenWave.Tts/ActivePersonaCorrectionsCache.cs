namespace GenWave.Tts;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

/// <summary>
/// The active persona's card corrections (SPEC F71.7, STORY-193): the card half of the F71.7 merge, a projection of
/// <see cref="ActivePersonaCardCache"/> (gh-#482). <see cref="Current"/> is a plain synchronous read so
/// <see cref="NormalizingTtsSynthesizer.Preview"/> (synchronous, SPEC F68.6) can use it with no await;
/// <see cref="RefreshIfStaleAsync"/> keeps the shared card warm from the async render path. Staleness: see
/// <see cref="ActivePersonaCardCache"/>.
/// </summary>
public sealed class ActivePersonaCorrectionsCache
{
    public static readonly TimeSpan StalenessBound = ActivePersonaCardCache.StalenessBound;

    // "No active persona, or a card with no corrections": a stable literal, distinct from SpeechCorrectionProvider's
    // own "no-corrections" sentinel (the station side of the merge), so the two "no rules" cases never collide and a
    // station-only deployment's render key never drifts.
    const string EmptyContentHash = "no-card-corrections";

    readonly CardProjection<Projected> projection;

    /// <summary>The DI shape: one view over the station's shared card cache.</summary>
    public ActivePersonaCorrectionsCache(ActivePersonaCardCache card) => projection = new(card, Project);

    /// <summary>A standalone view with its own card cache (tests, single-purpose callers).</summary>
    public ActivePersonaCorrectionsCache(IActivePersonaAccessor personaAccessor, TimeProvider timeProvider)
        : this(new ActivePersonaCardCache(personaAccessor, timeProvider)) { }

    public IReadOnlyList<SpeechCorrection> Current => projection.Value.Corrections;

    /// <summary>Fingerprint of <see cref="Current"/>; both come from the same card read.</summary>
    public string ContentHash => projection.Value.ContentHash;

    public Task RefreshIfStaleAsync(CancellationToken ct) => projection.Source.RefreshIfStaleAsync(ct);

    static Projected Project(PersonaCard? card)
    {
        IReadOnlyList<SpeechCorrection> corrections = card is { Corrections.Count: > 0 }
            ? card.Corrections.Select(correction => new SpeechCorrection(correction.From, correction.To)).ToList()
            : [];
        return new Projected(
            corrections, CorrectionsFingerprint.Compute(SpeechCorrectionSet.Create(corrections).Rules, EmptyContentHash));
    }

    sealed record Projected(IReadOnlyList<SpeechCorrection> Corrections, string ContentHash);
}
