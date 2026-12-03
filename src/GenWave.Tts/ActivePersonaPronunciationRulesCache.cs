namespace GenWave.Tts;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using ContextPronunciationRule = GenWave.Core.Domain.PronunciationRule;

/// <summary>
/// The active persona's card pronunciation rules (SPEC F97.3, F97.4): the card half of the pronunciation merge, a
/// projection of <see cref="ActivePersonaCardCache"/> (gh-#482). Staleness: see <see cref="ActivePersonaCardCache"/>.
/// </summary>
public sealed class ActivePersonaPronunciationRulesCache
{
    public static readonly TimeSpan StalenessBound = ActivePersonaCardCache.StalenessBound;

    // "No active persona, or a card with no pronunciation rules": distinct from PronunciationRuleProvider's own
    // "no-pronunciations" sentinel (the station side) so the two "no rules" cases never collide.
    const string EmptyContentHash = "no-card-pronunciations";

    readonly CardProjection<Projected> projection;

    /// <summary>The DI shape: one view over the station's shared card cache.</summary>
    public ActivePersonaPronunciationRulesCache(ActivePersonaCardCache card) => projection = new(card, Project);

    /// <summary>A standalone view with its own card cache (tests, single-purpose callers).</summary>
    public ActivePersonaPronunciationRulesCache(IActivePersonaAccessor personaAccessor, TimeProvider timeProvider)
        : this(new ActivePersonaCardCache(personaAccessor, timeProvider)) { }

    public IReadOnlyList<PronunciationRule> Current => projection.Value.Rules;

    /// <summary>Fingerprint of <see cref="Current"/>; both come from the same card read.</summary>
    public string ContentHash => projection.Value.ContentHash;

    public Task RefreshIfStaleAsync(CancellationToken ct) => projection.Source.RefreshIfStaleAsync(ct);

    static Projected Project(PersonaCard? card)
    {
        IReadOnlyList<PronunciationRule> rules = card is { Pronunciations.Count: > 0 }
            ? card.Pronunciations.Select(ToTtsRule).ToList()
            : [];
        return new Projected(rules, PronunciationRuleFingerprint.Compute(PronunciationRuleSet.Create(rules).Rules, EmptyContentHash));
    }

    static PronunciationRule ToTtsRule(ContextPronunciationRule rule) => new(rule.Pattern, rule.Word, rule.Ipa);

    sealed record Projected(IReadOnlyList<PronunciationRule> Rules, string ContentHash);
}
