namespace GenWave.Tts;

using Microsoft.Extensions.Logging;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.Logging;

/// <summary>
/// The active persona's speaking pace (<c>VoiceSpec.Pace</c>, SPEC F98.1-F98.3): a projection of
/// <see cref="ActivePersonaCardCache"/> (gh-#482). A single multiplier is already the render-key term, so there is no
/// separate fingerprint. Validation happens here via <see cref="TtsPace.Clamp"/>, never at the engine, so every reader
/// of <see cref="Current"/> gets a value safe to send to the engine.
///
/// <para>
/// <b>The degenerate-value WARN is latched</b>: one line per standing bad value, not one per card read, cleared when
/// a read comes back clean so a later relapse warns again. Keyed on the raw value (a card carries no id).
/// </para>
/// </summary>
public sealed class ActivePersonaPaceCache
{
    public static readonly TimeSpan StalenessBound = ActivePersonaCardCache.StalenessBound;

    readonly ILogger<ActivePersonaPaceCache> logger;
    readonly CardProjection<double> projection;
    readonly Lock warnLatch = new();

    // Guarded by warnLatch: two readers can project the same new card at once.
    double? lastWarnedDegenerateRawPace;

    /// <summary>The DI shape: one view over the station's shared card cache.</summary>
    public ActivePersonaPaceCache(ActivePersonaCardCache card, ILogger<ActivePersonaPaceCache> logger)
    {
        this.logger = logger;
        projection = new(card, Project);
    }

    /// <summary>A standalone view with its own card cache (tests, single-purpose callers).</summary>
    public ActivePersonaPaceCache(IActivePersonaAccessor personaAccessor, TimeProvider timeProvider, ILogger<ActivePersonaPaceCache> logger)
        : this(new ActivePersonaCardCache(personaAccessor, timeProvider), logger) { }

    public double Current => projection.Value;

    /// <summary>Refreshes the shared card, then validates the pace at once, so a bad card warns on refresh even before
    /// anyone reads <see cref="Current"/>.</summary>
    public async Task RefreshIfStaleAsync(CancellationToken ct)
    {
        await projection.Source.RefreshIfStaleAsync(ct);
        _ = projection.Value;
    }

    double Project(PersonaCard? card)
    {
        var rawPace = card?.Voice is { } voice ? voice.Pace : TtsPace.EngineDefault;
        lock (warnLatch)
        {
            if (TtsPace.IsDegenerate(rawPace))
                WarnOnceForDegenerateValue(rawPace, card?.Name);
            else
                lastWarnedDegenerateRawPace = null; // resolved clean: a later relapse warns again
        }
        return TtsPace.Clamp(rawPace);
    }

    void WarnOnceForDegenerateValue(double rawPace, string? personaName)
    {
        // double.Equals, not ==: NaN == NaN is false, so == would never dedupe the main value this latch exists for.
        if (lastWarnedDegenerateRawPace is { } lastWarned && lastWarned.Equals(rawPace))
            return;

        lastWarnedDegenerateRawPace = rawPace;
        var name = LogSanitize.Strip(personaName);
        logger.LogWarning(
            "Persona {PersonaName} has an invalid Pace ({RawPace}) — rendering at the engine " +
            "default ({EngineDefault}) instead of failing this render (SPEC F98.2)",
            name.Length > 0 ? name : "(unnamed)", rawPace, TtsPace.EngineDefault);
    }
}
