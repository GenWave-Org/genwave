using System.Text.Json.Serialization;

namespace GenWave.Core.Domain;

/// <summary>
/// A persona's portable DEFINITION (SPEC F71.1; ARCHITECTURE.md "Persona foundation"): the versioned
/// JSON document a station's <c>persona.definition</c> column stores, and the future export/import
/// format (Q4). Deliberately split from a persona's STATE — accrued memory (bits, callbacks, notes)
/// lives in <c>persona_memory</c> instead, Postgres-only and never exported — so this card only ever
/// describes who the DJ <i>is</i>, never what they remember.
///
/// <see cref="SchemaVersion"/> lets the shape evolve without a migration: only fields worth
/// querying/filtering by earn a relational column (<c>slug</c>, <c>enabled</c>); everything else
/// lives in this document (postgres-dba's "JSONB as a first-class document store" convention).
/// Validation IS deserialization (ARCHITECTURE.md) — a card that deserializes through
/// <see cref="PersonaCardSerializer"/> is a valid card; nothing further is asserted at this layer.
///
/// <see cref="Quirks"/> and <see cref="Lore"/> are open, evolving sets — prompt assembly samples 2-3
/// quirks per generation and never concatenates all of them (SPEC F71.3; wiring lands in STORY-193,
/// not here). <see cref="EnergyDisposition"/> is a station-DJ energy knob in the <c>-1..+1</c> range;
/// out-of-range values are a future prompt-assembly concern, not a card-construction one.
///
/// <see cref="Taste"/> (SPEC F79.1, F79.2, F82.1; ARCHITECTURE.md "Personalities on air") is
/// **additive** — the card stays schema major 1 — and carries only <c>source='authored'</c>
/// <see cref="TasteRule"/>s; export contains zero accrued/operator rows (F79.1), those live only in
/// the station's own <c>persona_taste</c> table. Unlike <see cref="Quirks"/>/<see cref="Lore"/>/
/// <see cref="Corrections"/>, <see cref="Taste"/> is nullable and omitted from JSON when null rather
/// than always written as <c>[]</c>: every card built before this field existed omits it entirely,
/// so a pre-F79 byte-stable pin round-trips unchanged (a caller that wants an explicit "no taste
/// rules yet" writes <c>[]</c> itself, which serializes just like the sibling collections).
///
/// <see cref="Pronunciations"/> (SPEC F97.1, F97.3; ARCHITECTURE.md "Make the DJs sound human") is
/// the card half of the pronunciation-rule merge — station settings (<c>Tts:Pronunciations</c>)
/// supply the other half, with the card winning on conflict (F97.4). Additive and
/// forward-compatible the same way <see cref="Taste"/> is: nullable, omitted from JSON when null, so
/// every pre-F97 card and every reader that predates this field is unaffected.
///
/// <see cref="QuirkRules"/> (SPEC F218.5) is the structured twin of <see cref="Quirks"/>, additive the
/// same way: nullable, omitted from JSON when null, so an old card round-trips byte-identically.
/// <see cref="Quirks"/> stays authoritative for older readers; every rule's text also appears in it
/// (the import route enforces this, <c>PersonaCardQuirkRulesValidator</c>).
///
/// <see cref="Voices"/> (SPEC F219.7) is the per-engine voice map, additive the same way: nullable,
/// omitted from JSON when null, schema stays major 1. <see cref="Voice"/> stays authoritative for older
/// readers. Writers keep lockstep through <see cref="WithVoice"/>; imports are checked by PersonaCardVoicesValidator.
///
/// <see cref="Color"/> (gh-#261) is the DJ's palette token, additive the same way.
/// </summary>
public sealed record PersonaCard(
    int SchemaVersion,
    string Name,
    string Tagline,
    string Soul,
    IReadOnlyList<string> Quirks,
    VoiceSpec Voice,
    double EnergyDisposition,
    IReadOnlyList<string> Lore,
    IReadOnlyList<PersonaCorrection> Corrections,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TasteRule>? Taste = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PronunciationRule>? Pronunciations = null)
{
    /// <summary>
    /// SPEC F218.5 (PLAN T683) — structured twin of <see cref="Quirks"/>; <see langword="null"/> on every
    /// card built before this field existed, and then omitted from JSON so those cards round-trip
    /// byte-identically. Writers keep it in lockstep with <see cref="Quirks"/>: every rule's text also
    /// appears there.
    ///
    /// <para>
    /// <b>Declared as an init-only body property, not a 12th primary-constructor parameter</b> — the
    /// SAME precedent as <see cref="SegmentRequest.Speaker"/> (PLAN T524): this record already shipped
    /// with an 11-arg <c>ctor</c> and <c>Deconstruct</c>, so every site that sets this uses an
    /// object-initializer/<c>with</c> expression. <see cref="JsonPropertyOrderAttribute"/> keeps it
    /// serialized after the positional members, i.e. last.
    /// </para>
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyOrder(100)]
    public IReadOnlyList<QuirkRule>? QuirkRules { get; init; }

    /// <summary>
    /// SPEC F219.7 (PLAN T751) — the voice this persona uses on each TTS engine, <c>{engine: voiceId}</c>;
    /// <see langword="null"/> on every card built before this field existed, and then omitted from JSON
    /// so those cards round-trip byte-identically. Read through <see cref="VoicesByEngine"/> (which
    /// covers the absent case); write through <see cref="WithVoice"/>, which
    /// keeps this and <see cref="Voice"/> in lockstep. Init-only body property for the same reason as
    /// <see cref="QuirkRules"/>: the published constructor must not change.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyOrder(101)]
    public IReadOnlyDictionary<string, string>? Voices { get; init; }

    /// <summary>
    /// gh-#261 — the DJ's colour as a palette token name (<c>"teal"</c>), never a hex; null when the card
    /// picks none, and then omitted from JSON so an old card round-trips byte-identically. A well-formed
    /// token this station does not know is kept verbatim and renders the default (<c>DjColors</c>).
    /// Init-only body property for the same reason as <see cref="QuirkRules"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyOrder(102)]
    public string? Color { get; init; }

    /// <summary>
    /// The voice per engine, always populated: <see cref="Voices"/> when present, else the one-entry map
    /// <c>{Voice.Engine: Voice.VoiceId}</c> (F219.7). Never serialized (it is a method).
    /// </summary>
    public IReadOnlyDictionary<string, string> VoicesByEngine() =>
        Voices ?? new Dictionary<string, string> { [Voice.Engine] = Voice.VoiceId };

    /// <summary>
    /// THE lockstep rule for writers that set <see cref="Voice"/> (F219.7, F219.10) — the one owner; every
    /// writer (persona edit, create with a map) goes through here. Returns a card whose <see cref="Voice"/> is
    /// <paramref name="voice"/> and whose map agrees with it.
    ///
    /// <para>
    /// When <see cref="Voices"/> is absent it stays absent (the one-entry read-through already agrees, and an old
    /// card stays byte-stable). When present: the card's own engine is <c>voice.Engine</c>, where the legacy empty
    /// name means <c>kokoro</c> (the canonical key — an empty key is never stored, and an explicit <c>kokoro</c>
    /// entry beats an empty-named one, as <c>VoiceMap</c> reads them); engine names compare ignoring case; entries
    /// with a blank voice id are never stored; the own-engine entry is set to <c>voice.VoiceId</c> (so
    /// <see cref="Voice"/> wins over a disagreeing entry), or removed when that id is blank (no voice to agree
    /// with); every other engine's voice survives.
    /// </para>
    /// </summary>
    public PersonaCard WithVoice(VoiceSpec voice) =>
        Voices is null
            ? this with { Voice = voice }
            : this with { Voice = voice, Voices = Merge(Voices, voice) };

    // The canonical name of the legacy empty engine. A published card may not reference GenWave.Tts, so this
    // mirrors VoiceEngineProfiles.KokoroName; a Tts spec (Story556_LegacyEngineNamesKokoro) pins the two equal.
    private const string LegacyEngineCanonicalName = "kokoro";

    private static Dictionary<string, string> Merge(IReadOnlyDictionary<string, string> map, VoiceSpec voice)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Legacy-named entries first, so an explicit kokoro entry wins over an empty-named one.
        foreach (var (engine, voiceId) in map.OrderBy(e => e.Key.Length == 0 ? 0 : 1))
        {
            if (!string.IsNullOrWhiteSpace(voiceId))
                merged[Canonical(engine)] = voiceId;
        }

        if (string.IsNullOrWhiteSpace(voice.VoiceId))
            merged.Remove(Canonical(voice.Engine));
        else
            merged[Canonical(voice.Engine)] = voice.VoiceId;

        return merged;
    }

    private static string Canonical(string engine) => engine.Length == 0 ? LegacyEngineCanonicalName : engine;

    /// <summary>
    /// The only <see cref="SchemaVersion"/> major this codebase writes or, on import, accepts (SPEC
    /// F71.1, F79.2) — single source of truth for both writers: <c>LegacyPersonaCardMapper.BuildCard</c>
    /// stamps every reconciled card with this value, and the import route (STORY-209, PLAN T67)
    /// rejects any card whose <see cref="SchemaVersion"/> exceeds it, naming both versions in the
    /// rejection (F79.2's forward-compat contract — a NEWER major is refused; unknown fields within
    /// the CURRENT major are silently tolerated by ordinary deserialization).
    /// </summary>
    public const int CurrentSchemaVersion = 1;
}
