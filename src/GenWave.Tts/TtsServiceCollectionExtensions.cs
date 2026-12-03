using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using GenWave.Core.Abstractions;
using GenWave.Core.TalkRules;
using GenWave.Loudness;

namespace GenWave.Tts;

/// <summary>
/// Composition of the TTS service (gitea-#243): options, copy-writer chain, synthesizer/voices clients,
/// and the safe-segment authoring pipeline. The host wires the whole service with one call; a
/// module overrides individual seams (<see cref="ISegmentCopyWriter"/>, <see cref="ITtsSynthesizer"/>,
/// …) after this runs.
/// </summary>
public static class TtsServiceCollectionExtensions
{
    public static IServiceCollection AddGenWaveTts(this IServiceCollection services, IConfiguration configuration)
    {
        // Event-seam default (gitea-#246): TtsSegmentSource publishes SegmentGenerated; TryAdd so the
        // host's real binding (AddGenWavePlayout) wins.
        services.TryAddSingleton<IStationEventSink, NoOpStationEventSink>();

        // Patter-lane fact source default (SPEC F107.5, STORY-298, PLAN T225) — mirrors
        // IStationEventSink's own shape immediately above: TryAdd so the T226 Host wiring, once it
        // registers the real GenWave.Context.ContextPipeline binding, overrides it. This project has
        // no reference to GenWave.Context (an L1 project one layer further out) and never needs one —
        // the seam lives in GenWave.Core precisely so LlmCopyWriter can depend on the contract alone.
        services.TryAddSingleton<IContextPatterFactSource, NoOpContextPatterFactSource>();

        // Show-flavor patter line default (SPEC F116.3, STORY-308, PLAN T249) — the exact same
        // TryAdd-default-overridden-by-the-Host idiom as IContextPatterFactSource immediately above:
        // this project has no reference to GenWave.Orchestration (an L1 project one layer further
        // out) either, and never needs one — the seam lives in GenWave.Core so LlmCopyWriter can
        // depend on the contract alone. The Host's real GenWave.Orchestration.ShowFlavorLineGate
        // binding (StationOptionsServiceCollectionExtensions) overrides this with plain AddSingleton.
        services.TryAddSingleton<IShowFlavorLineSource, NoOpShowFlavorLineSource>();

        // TTS options — validated at startup; RenderBudgetSeconds must be positive.
        services
            .AddOptions<TtsOptions>()
            .Bind(configuration.GetSection(TtsOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Fallback chain options (SPEC F70.1, F99.2, STORY-190, STORY-257, gh-#147) — registered
        // unconditionally, mirroring LlmOptions below: an empty chain (the shipped default — no
        // Tts:Fallback:Profiles, no legacy Tts:Fallback:Endpoint) just means FallbackTtsSynthesizer
        // stays a pass-through to whichever primary was chosen below (Kokoro, or Piper on the
        // piper-only opt-in) — an operator configures Tts:Fallback:Profiles/Endpoint deliberately
        // to opt IN to substitution (F99.2).
        // IOptionsMonitor<TtsFallbackOptions> (not IOptions) is what FallbackTtsSynthesizer and
        // PiperHealthProbe read per call, so a live edit to the legacy Endpoint/Voice keys applies
        // without a restart. TtsFallbackOptionsValidator + ValidateOnStart is the gh-#147
        // fail-loudly gate: an unknown engine kind or a bad endpoint in Tts:Fallback:Profiles
        // kills the boot with a keyed message instead of skipping hops silently on air.
        services
            .AddOptions<TtsFallbackOptions>()
            .Bind(configuration.GetSection(TtsFallbackOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<TtsFallbackOptions>, TtsFallbackOptionsValidator>();

        // Engine registry (SPEC F219.1, F219.6) — Tts:Engines:<name>, seeded from the legacy
        // Tts:Endpoint / Tts:PiperPrimaryEndpoint keys; an unknown profile or blank endpoint fails boot.
        // The registry reads IOptionsMonitor, and the seeding reads the live Tts:Endpoint, so a saved
        // Tts:Endpoint / Tts:Engines reaches the next lookup with no restart (SPEC F219.3). The seed
        // binds the Tts section afresh instead of reading IOptionsMonitor<TtsOptions>: on a reload
        // each monitor rebuilds eagerly, and this one can run before TtsOptions' own cache refreshes.
        services
            .AddOptions<VoiceEnginesOptions>()
            .Bind(configuration.GetSection(VoiceEnginesOptions.Section))
            .PostConfigure(engines => VoiceEngineSeeding.Seed(
                engines, configuration.GetSection(TtsOptions.Section).Get<TtsOptions>() ?? new TtsOptions()))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<VoiceEnginesOptions>, VoiceEnginesOptionsValidator>();
        services.AddSingleton<IVoiceEngineRegistry>(sp =>
            new VoiceEngineRegistry(sp.GetRequiredService<IOptionsMonitor<VoiceEnginesOptions>>()));
        // The engine every render uses, resolved per read from the live Tts:Engine (SPEC F219.3).
        // The per-kind answer (SPEC F219.21) needs the by-kind map and the chain, so the routed wrapper is the one
        // IActiveVoiceEngine; ActiveVoiceEngine stays the plain Tts:Engine lookup it wraps.
        services.AddSingleton<ActiveVoiceEngine>();
        services.AddSingleton<IActiveVoiceEngine, RoutedActiveVoiceEngine>();
        // Per-engine voice maps resolve against that engine (SPEC F219.8).
        services.AddSingleton<IVoiceResolver, ActiveEngineVoiceResolver>();

        // Per-kind engine override map (SPEC F70.3, STORY-191) — a raw JSON leaf, not
        // DataAnnotations-validated: malformed JSON (or an unknown kind/engine entry) degrades to
        // no per-kind overrides with a WARN (TtsEngineByKindProvider) rather than failing boot,
        // mirroring Tts:Corrections' own operator-data discipline below.
        services
            .AddOptions<TtsEngineByKindOptions>()
            .Bind(configuration.GetSection(TtsEngineByKindOptions.Section));
        services.AddSingleton<TtsEngineByKindProvider>();

        // Live sound-tag cap (SPEC F219.16/.17): Tts:SoundTags:MaxPerBreak, re-read per render.
        services
            .AddOptions<TtsSoundTagsOptions>()
            .Bind(configuration.GetSection(TtsSoundTagsOptions.Section));
        services.AddSingleton<ISoundTagCapProvider, OptionsMonitorSoundTagCapProvider>();
        services.AddSingleton<SoundTagRenderGate>();
        services.AddSingleton<ISoundTagOfferProvider, ActiveEngineSoundTagOfferProvider>();

        // LLM options — registered unconditionally (SPEC F34.2); an empty Llm:Endpoint just means
        // LlmCopyWriter stays disabled. IOptionsMonitor<LlmOptions> (not IOptions) is what
        // LlmCopyWriter reads per render, so a live edit to Llm:Endpoint/Model/TimeoutSeconds/
        // MaxCopyChars applies without a restart (F36.2). DegradationPin (SPEC F69.3) rides the
        // same options class/section — it is one more Llm:* leaf, not a separate config surface.
        services
            .AddOptions<LlmOptions>()
            .Bind(configuration.GetSection(LlmOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // F220.18: TalkRules:Mode, read per written talk through the monitor so a live PUT applies to the next one.
        services
            .AddOptions<TalkRulesOptions>()
            .Bind(configuration.GetSection(TalkRulesOptions.Section))
            .Validate(options => TalkRulesModes.IsValid(options.Mode), "TalkRules:Mode must be legacy, shadow or rules.")
            .ValidateOnStart();

        // gh-#253: the live Llm:MaxCopyChars seam the patter-duration estimator's cold tier reads
        // (ICopyBoundsProvider lives in GenWave.Abstractions; LlmOptions lives HERE, so this project
        // owns the adapter). TryAdd so a host or test that binds its own bounds source wins.
        services.TryAddSingleton<ICopyBoundsProvider, OptionsMonitorCopyBoundsProvider>();

        // Degradation thresholds (SPEC F69.2, STORY-188) — deployment-tunable, not allowlisted
        // (see DegradationOptions' own remarks for why). ValidateOnStart mirrors every other
        // options class in this method.
        services
            .AddOptions<DegradationOptions>()
            .Bind(configuration.GetSection(DegradationOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Crosstalk two-voice banter (SPEC F127.4, F127.8, STORY-326, PLAN T282) — the ONE knob
        // CrosstalkScriptWriter reads (DurationTargetSeconds); Crosstalk:Shows/EveryNthAiring
        // (F127.8, PLAN T285) share this SAME section/options class but are read by
        // GenWave.Orchestration.CrosstalkPlanner through the Host's ICrosstalkScopeProvider binding
        // instead, never by anything in this project.
        // IOptionsMonitor<CrosstalkOptions> (not IOptions), mirroring every other live-adjustable
        // options class in this method — a live PUT reaches the very next generation attempt with no
        // api restart. CrosstalkScriptWriter is a plain singleton with zero eager I/O in its
        // constructor (Story125's zero-I/O invariant) — every dependency it takes is itself a cheap
        // seam, so registering it here never touches the network.
        services
            .AddOptions<CrosstalkOptions>()
            .Bind(configuration.GetSection(CrosstalkOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<CrosstalkScriptWriter>();

        // Crosstalk per-line render + assembly (SPEC F127.5, F127.6, STORY-327, PLAN T284) —
        // CrosstalkScriptWriter's own sibling immediately above turns a completion into a validated
        // script; this turns a validated script into one mixed, measured asset. Depends on
        // ILoudnessAnalyzer/ICueAnalyzer exactly like TtsSegmentSource below does — neither is
        // registered by this method (GenWave.MediaLibrary's AddMediaLibrary owns that binding, called
        // by the Host alongside this one) — so this registration is only ever resolvable once the
        // Host has wired both, the same standing assumption TtsSegmentSource's own registration
        // already makes. A plain singleton with zero eager I/O in its constructor (Story125's
        // zero-I/O invariant): every dependency here is itself a cheap seam, so registering it never
        // touches the network or the filesystem. No caller resolves it yet — T286's stock worker is
        // the first (a LATER task).
        services.AddSingleton<CrosstalkAssembler>();

        // The widened cast-render authoring tail (SPEC F161.2, F161.3; STORY-391; PLAN T401) — the
        // SafeSegmentAuthor/ISafeSegmentAuthor precedent immediately above generalized for a 1-3
        // voice cast and a caller-confirmed eligibility flip: registered behind ICastSegmentAuthor
        // too (T401 review F1) so GenWave.Ads' AdRenderService (this seam's one caller, across the
        // project boundary) can be exercised in unit tests with a fake, the exact reason
        // ISafeSegmentAuthor exists one sibling over. A plain singleton with zero eager I/O in its
        // constructor (Story125's zero-I/O invariant): CrosstalkAssembler/IAuthoredCatalogWriter/
        // ILogger are each already cheap seams. Never referenced FROM this project (GenWave.Tts must
        // never reference GenWave.Ads, the AdScriptWriter/AdScriptValidator precedent above already
        // documents why) — only resolved BY it, through the Host composition root.
        services
            .AddSingleton<CastSegmentAuthor>()
            .AddSingleton<ICastSegmentAuthor>(sp => sp.GetRequiredService<CastSegmentAuthor>());

        // Ad spot script writer (SPEC F160.1, F160.2, STORY-390, PLAN T400) — needs no options
        // binding of its own: every live value AdScriptWriter's prompt/generation-cap math reads
        // (SpotSeconds, Posture, MaxLineChars, ToleranceRatio) arrives per-call on AdScriptWriteRequest,
        // since the Ads:* section it would otherwise read lives in GenWave.Ads, a project this one must
        // never reference (L10) — see that record's own remarks. A plain singleton with zero eager I/O
        // in its constructor (Story125's zero-I/O invariant), the CrosstalkScriptWriter precedent
        // immediately above. No caller resolves it yet — T402's AdSpotWorker (GenWave.Ads) is the
        // first (a LATER task, the CrosstalkAssembler precedent below).
        services.AddSingleton<AdScriptWriter>();
        services.AddSingleton<AdBriefSuggester>(); // gh-#691

        // Injected clock for DegradationController's cooldown math (no DateTime.Now anywhere in
        // this feature) — TryAdd so a host or test that already registers its own TimeProvider wins.
        services.TryAddSingleton(TimeProvider.System);

        // Operator pronunciation corrections (SPEC F68.5, STORY-185) — a raw JSON leaf, not
        // DataAnnotations-validated: malformed JSON degrades to no corrections with a WARN
        // (SpeechCorrectionProvider) rather than failing boot, since Tts:Corrections is
        // operator-authored data, not deployment topology.
        services
            .AddOptions<TtsCorrectionsOptions>()
            .Bind(configuration.GetSection(TtsCorrectionsOptions.Section));
        services.AddSingleton<SpeechCorrectionProvider>();

        // The active persona's card (gh-#482): a bounded-TTL cache over the Host-provided IActivePersonaAccessor (the
        // same seam LlmCopyWriter reads for prompt assembly) — see its own remarks for why a TTL, not an OnChange
        // subscription, is the honest mechanism at this layer. Then the card-corrections half of the F71.7 merge.
        // gh-#482: ONE card read per staleness window feeds all three card views (corrections, pronunciations, pace).
        // Factory registrations, because each view also has a standalone (accessor, clock) constructor that DI would
        // otherwise prefer, giving each view a private card cache again.
        services.AddSingleton<ActivePersonaCardCache>();
        services.AddSingleton(sp => new ActivePersonaCorrectionsCache(sp.GetRequiredService<ActivePersonaCardCache>()));

        // Station pronunciation rules (SPEC F97.3, STORY-253) — a raw JSON leaf, mirroring
        // Tts:Corrections above exactly: malformed JSON degrades to no rules with a WARN
        // (PronunciationRuleProvider) rather than failing boot.
        services
            .AddOptions<TtsPronunciationsOptions>()
            .Bind(configuration.GetSection(TtsPronunciationsOptions.Section));
        services.AddSingleton<PronunciationRuleProvider>();

        // Card-pronunciations half of the F97.3/F97.4 merge seam — a view over the same card cache.
        services.AddSingleton(sp => new ActivePersonaPronunciationRulesCache(sp.GetRequiredService<ActivePersonaCardCache>()));

        // Card speaking-pace seam (SPEC F98.1-F98.3, STORY-255, PLAN T140) — the third view over the same card
        // cache; validates VoiceSpec.Pace when it projects (TtsPace.Clamp, WarnOnce-latched), never at the engine.
        services.AddSingleton(sp => new ActivePersonaPaceCache(
            sp.GetRequiredService<ActivePersonaCardCache>(), sp.GetRequiredService<ILogger<ActivePersonaPaceCache>>()));

        // Speaker-snapshot seam (SPEC F189.2, gh-#772, PLAN T525) — reads a persona's card ONCE
        // into one SpeakerSnapshot rather than the ambient ActivePersona*Cache trio re-read at
        // render time. TryAdd: IPersonaCardByIdSource has no default here (Host owns the only
        // production binding); a test/host that never resolves this seam pays nothing.
        services.TryAddSingleton<ISpeakerSnapshotSource, SpeakerSnapshotSource>();

        // Fired-rule observability (SPEC F68.7, STORY-186 AC3) — one counter set for the process
        // lifetime, incremented by NormalizingTtsSynthesizer and read by GET /api/tts/corrections-stats.
        services.AddSingleton<CorrectionsFiredStats>();

        // Fired-rule observability for pronunciation rules (SPEC F97.5, F100.1, STORY-253 AC4) — the
        // pronunciation-rule sibling of CorrectionsFiredStats immediately above. PronunciationRuleHitReporter
        // is resolved automatically as an ordinary constructor dependency by SpeechEngineClient's and
        // KokoroFallbackRenderer's own AddHttpClient<T> registrations below — no explicit factory needed
        // here, only the two singletons themselves.
        services.AddSingleton<PronunciationRuleHitStats>();
        services.AddSingleton<PronunciationRuleHitReporter>();

        // Dependency health probes (SPEC F70.2, STORY-187): the verdict store lives here — TTS
        // owns the read seam its own render-time fallback logic (T34) will consume — registered
        // concretely once and exposed under IDependencyHealth, mirroring the
        // NormalizingTtsSynthesizer/LlmCopyWriter "one instance, every interface" shape below.
        // The probes themselves live here too (Ollama/Kokoro endpoints are Tts:Endpoint/
        // Llm:Endpoint, already this project's own options) with the same no-BaseAddress typed
        // HttpClient discipline as SpeechEngineClient/KokoroVoiceLister — each is added to the
        // IDependencyProbe collection declaratively; the Host's DependencyHealthProbeService
        // (GenWave.Host) resolves IEnumerable<IDependencyProbe> and drives the cadence, wholly
        // unaware of which probes exist.
        services.AddSingleton<DependencyHealthStore>();
        services.AddSingleton<IDependencyHealth>(sp => sp.GetRequiredService<DependencyHealthStore>());

        services.AddHttpClient<OllamaHealthProbe>();
        services.AddSingleton<IDependencyProbe>(sp => sp.GetRequiredService<OllamaHealthProbe>());

        // LLM context window (SPEC F218.21, STORY-539): the probe rides the same cadence; one
        // LlmContextWindow instance serves both the probe (writer) and ILlmContextWindow (readers).
        // IHttpClientFactory comes from the typed AddHttpClient<OllamaHealthProbe>() above.
        services.AddSingleton<OllamaContextClient>();
        services.AddSingleton<LlmContextWindow>();
        services.AddSingleton<ILlmContextWindow>(sp => sp.GetRequiredService<LlmContextWindow>());
        services.AddSingleton<LlmContextWindowProbe>();
        services.AddSingleton<IDependencyProbe>(sp => sp.GetRequiredService<LlmContextWindowProbe>());

        services.AddHttpClient<KokoroHealthProbe>();
        services.AddSingleton<IDependencyProbe>(sp => sp.GetRequiredService<KokoroHealthProbe>());

        // Piper fallback probe (SPEC F70.1, F70.2, STORY-190) — third IDependencyProbe entry;
        // DependencyHealthProber (and the Host's DependencyHealthProbeService driving it) needed no
        // change at all to pick this up.
        services.AddHttpClient<PiperHealthProbe>();
        services.AddSingleton<IDependencyProbe>(sp => sp.GetRequiredService<PiperHealthProbe>());

        // TTS wiring: ISegmentCopyWriter is the copy-writer seam (SPEC F34.1) TtsSegmentSource
        // consumes. TemplateCopyWriter is registered concretely as the terminal fallback rung;
        // LlmCopyWriter (SPEC F34.2-F34.5) authors LeadIn/BackAnnounce from the configured LLM and
        // degrades to TemplateCopyWriter on any miss, including a disabled (empty Llm:Endpoint)
        // writer. LlmCopyStatusHolder is the in-memory last-attempt record GET /api/status
        // (STORY-125) reads, and now also DegradationController's drop signal (SPEC F69.2).
        //
        // ISegmentCopyWriter itself resolves to DegradationGatedCopyWriter (SPEC F69.1, F69.4,
        // STORY-188), NOT LlmCopyWriter directly — the one and only place degradation mode gates a
        // render (see its own remarks). IPersonaPreviewWriter stays bound straight to LlmCopyWriter,
        // unchanged, so operator-explicit previews never pass through the gate at all.
        services
            .AddSingleton<PatterTemplateRenderer>()
            .AddSingleton<TemplateCopyWriter>()
            .AddSingleton<LlmCopyStatusHolder>()
            .AddSingleton<DegradationController>()
            // IDegradationModeReader (SPEC F73.1, STORY-196, T41): the same DegradationController
            // singleton above, exposed under the narrow read-only seam LlmCopyWriter depends on for
            // its LlmCallRing mode stamp — mirrors the IDependencyHealth/DependencyHealthStore "one
            // instance, multiple interfaces" shape a few lines below.
            .AddSingleton<IDegradationModeReader>(sp => sp.GetRequiredService<DegradationController>())
            // LlmCallRing (SPEC F73.1-F73.4, STORY-196, T41): the admin call inspector's in-memory
            // ring — GET /api/llm-calls (GenWave.Host) reads the SAME singleton LlmCopyWriter
            // records into. No persistence dependency of any kind (F73.3) — see its own remarks.
            .AddSingleton<LlmCallRing>()
            // LlmCallCauseCounters (SPEC F139.2, STORY-353, PLAN T330): the rolling 24h cause
            // counters, DELIBERATELY a separate singleton from LlmCallRing immediately above rather
            // than composed inside it — see that class's own remarks for why (LlmCallRing's F73.3
            // structural proof pins its constructor to exactly one parameter).
            .AddSingleton<LlmCallCauseCounters>()
            // LlmCallRecorder (SPEC F139.1/F139.2, STORY-353, PLAN T330 review finding F2): the ONE
            // Record call site LlmCopyWriter/CrosstalkScriptWriter (both here) and CrosstalkStockWorker
            // (GenWave.Host, resolved directly) now depend on as a REQUIRED constructor param, in place
            // of taking LlmCallRing/LlmCallCauseCounters separately — see that class's own remarks for
            // why folding the two writes into one call site closes the "delete only the counter half"
            // mutation gap the pre-recorder duplication left open.
            .AddSingleton<LlmCallRecorder>()
            // LlmCopyWriter also consumes IActivePersonaAccessor (a host-registered seam) —
            // resolved per LLM render only, composing the active persona's backstory + style into
            // the prompt (SPEC F35.2/F35.3). Registered concretely ONCE and exposed under BOTH
            // seams it implements — the on-air copy-writer chain (always-succeeds, template
            // fallback) and the preview-only IPersonaPreviewWriter (never silently degrades, SPEC
            // F35.6/T7) — so the persona preview endpoint reuses the exact same prompt-building/
            // hygiene instance the feeder does, never a second parallel writer.
            .AddSingleton<LlmCopyWriter>()
            // DJ-line snapshot source (SPEC F220.7, PLAN T780): builds the talk-rule snapshot from the writer's inputs.
            // Not wired into the writer yet.
            .AddSingleton<ITalkSnapshotSource<DjLineSnapshotInput>, DjLineSnapshotSource>()
            // Shadow hook (SPEC F220.18-F220.19, PLAN T788): LlmCopyWriter resolves it optionally; it judges only while the
            // live TalkRules:Mode is shadow.
            .AddSingleton<DjLineShadowCheck>()
            // DJ-line rules-mode flow (SPEC F220.10-F220.16, PLAN T800): LlmCopyWriter resolves it optionally and hands the
            // whole render over while the live TalkRules:Mode is rules.
            .AddSingleton<DjLineRulesFlow>()
            // Chat snapshot source (SPEC F220.7, PLAN T781): same shape for crosstalk.
            .AddSingleton<ITalkSnapshotSource<ChatSnapshotInput>, ChatSnapshotSource>()
            // Chat shadow hook (SPEC F220.18-F220.19, PLAN T789): CrosstalkScriptWriter resolves it optionally; it judges only
            // while the live TalkRules:Mode is shadow.
            .AddSingleton<ChatShadowCheck>()
            // Chat rules-mode flow (SPEC F220.10-F220.16, PLAN T801): CrosstalkScriptWriter resolves it optionally and hands the
            // whole chat over while the live TalkRules:Mode is rules.
            .AddSingleton<ChatRulesFlow>()
            // The life extractor's own completion seam (SPEC F218.17, PLAN T704): same endpoint/key/timeout, called
            // only from the background LifeExtractionService, never from the render path.
            .AddSingleton<ILifeClaimLlm, LifeClaimLlm>()
            .AddSingleton<IPersonaPreviewWriter>(sp => sp.GetRequiredService<LlmCopyWriter>())
            // IAnnouncementCopyWriter (SPEC F144.3, STORY-358, PLAN T342): the SAME "register
            // concretely once, expose under every seam it implements" idiom IPersonaPreviewWriter
            // just established one line up — the Orchestrator's flavored-announcement vend step
            // reuses this exact writer instance (single-flight gate, LlmCallRing, everything),
            // never a second parallel LLM client.
            .AddSingleton<IAnnouncementCopyWriter>(sp => sp.GetRequiredService<LlmCopyWriter>())
            .AddSingleton<DegradationGatedCopyWriter>()
            .AddSingleton<ISegmentCopyWriter>(sp => sp.GetRequiredService<DegradationGatedCopyWriter>())
            // TtsSegmentSource registered concretely ONCE and exposed under BOTH seams it implements
            // (mirrors LlmCopyWriter's ISegmentCopyWriter/IPersonaPreviewWriter split above) —
            // IVerbatimSegmentRenderer (SPEC F144.2, PLAN T341) is the announcement vend's zero-LLM
            // render path; ITtsSegmentSource is every ordinary kind's — so an announcement's verbatim
            // render reuses the exact same caching/loudness/cue/blurb-dir machinery the feeder does,
            // never a second parallel pipeline.
            .AddSingleton<TtsSegmentSource>()
            .AddSingleton<ITtsSegmentSource>(sp => sp.GetRequiredService<TtsSegmentSource>())
            .AddSingleton<IVerbatimSegmentRenderer>(sp => sp.GetRequiredService<TtsSegmentSource>());

        // TTS/voices clients deliberately carry no BaseAddress (SPEC F36.1–F36.2, F36.4) —
        // Tts:Endpoint is read from IOptionsMonitor<TtsOptions>.CurrentValue and an absolute URI is
        // built per call inside SpeechEngineClient, so a live PUT to
        // Tts:Endpoint applies to the next render/voices call with no api restart.
        // IOptionsMonitor<TtsOptions> is resolved automatically as an ordinary constructor
        // dependency — no configure delegate needed on either registration.
        // Voices listing (SPEC F29.4, STORY-097): same Tts:Endpoint as the synthesizer above — no
        // separate config key for the voices call. CachedVoiceLister wraps KokoroVoiceLister (over SpeechEngineClient)
        // with a ~5 min in-memory TTL so a Safe content form load never round-trips Kokoro on
        // every keystroke.
        services.AddTransient<KokoroVoiceLister>();

        // The engine-agnostic OpenAI-style speech client (SPEC F219.4-F219.5, PLAN T746): the one
        // egress type for any VoiceEngine — the active-engine primary and
        // KokoroVoiceLister above both delegate to it.
        // No client-wide timeout (T771a): each request carries its own cap, so a long engine budget (F219.6) is not cut at the 100 s default.
        services.AddHttpClient<SpeechEngineClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);

        // What the speech renders are doing per engine (PLAN T768a): fed by SpeechEngineClient, read by the voice tile's warm-up.
        services.AddSingleton<EngineRenderActivity>();

        // Live LLM-model listing (SPEC F205.7, STORY-479, PLAN T580) — the LLM-side sibling of
        // KokoroVoiceLister immediately above: same Llm:Endpoint the completions call itself uses,
        // no separate config key. The Host's LlmModelChoiceProbe (GenWave.Host, through
        // ProbedChoiceCache) is the only caller — this registration alone makes no HTTP call.
        services.AddHttpClient<OpenAiModelLister>();
        services.AddSingleton<ILlmModelLister>(sp => sp.GetRequiredService<OpenAiModelLister>());

        // Fallback-chain hop renderers (SPEC F70.1, STORY-190, gh-#147) — one per engine kind,
        // exposed under IFallbackProfileRenderer for FallbackTtsSynthesizer's by-kind lookup (the
        // same AddHttpClient-then-AddSingleton shape as the probes above). Same no-BaseAddress
        // discipline: each hop's endpoint arrives per call from its TtsFallbackProfile.
        services.AddHttpClient<PiperTtsSynthesizer>();
        services.AddSingleton<IFallbackProfileRenderer>(sp => sp.GetRequiredService<PiperTtsSynthesizer>());
        services.AddHttpClient<KokoroFallbackRenderer>();
        services.AddSingleton<IFallbackProfileRenderer>(sp => sp.GetRequiredService<KokoroFallbackRenderer>());

        // LlmCopyWriter's HTTP client (SPEC F34.3, F36.2): deliberately no BaseAddress here — the
        // endpoint comes from IOptionsMonitor<LlmOptions>.CurrentValue per render, so a live PUT
        // to Llm:Endpoint takes effect on the next call without an api restart.
        // MaxResponseContentBufferSize bounds a completions reply (T3 review finding) — a
        // misbehaving/compromised endpoint can't make this writer buffer an unbounded response body.
        services.AddHttpClient(LlmCopyWriter.HttpClientName, client =>
        {
            client.MaxResponseContentBufferSize = LlmCopyWriter.MaxResponseContentBytes;
        });

        services
            // IOptionsMonitor<TtsOptions> (not the KokoroVoiceLister's own snapshot) so a
            // repointed Tts:Endpoint invalidates the short TTL cache instead of serving the OLD
            // endpoint's voice list for up to 5 more minutes (SPEC F36.4). Registered concretely
            // ONCE and exposed under BOTH seams it implements (mirrors LlmCopyWriter's
            // ISegmentCopyWriter/IPersonaPreviewWriter split above) — IVoiceListingCache (SPEC
            // F166.4, PLAN T413) is voice-pack install's own post-write "make the very next
            // GET /api/voices honest again" lever, so it must invalidate the SAME cache instance
            // GET /api/voices itself reads through ITtsVoiceLister, never a second parallel cache.
            .AddSingleton(sp =>
                new CachedVoiceLister(
                    sp.GetRequiredService<KokoroVoiceLister>(),
                    sp.GetRequiredService<IOptionsMonitor<TtsOptions>>(),
                    TimeSpan.FromMinutes(5)))
            .AddSingleton<ITtsVoiceLister>(sp => sp.GetRequiredService<CachedVoiceLister>())
            .AddSingleton<IVoiceListingCache>(sp => sp.GetRequiredService<CachedVoiceLister>())
            // FallbackTtsSynthesizer (SPEC F70.1, F70.4, STORY-190, gh-#147) sits BELOW
            // NormalizingTtsSynthesizer, executing the ordered fallback chain — the primary first,
            // then each configured hop — see its own remarks for the routing rule. The primary is
            // ActiveEngineSynthesizer: the engine is looked up per render from the live Tts:Engine
            // (SPEC F219.3); the piper-only opt-in (SPEC F99.4, STORY-257) resolves to the piper
            // engine through ActiveVoiceEngine's own rule. Registered concretely once; nothing
            // else in this project resolves it directly.
            .AddSingleton<FallbackTtsSynthesizer>(sp =>
            {
                var active = sp.GetRequiredService<IActiveVoiceEngine>();
                ITtsSynthesizer primary = new ActiveEngineSynthesizer(
                    active,
                    sp.GetRequiredService<SpeechEngineClient>());

                return new FallbackTtsSynthesizer(
                    primary,
                    sp.GetServices<IFallbackProfileRenderer>(),
                    sp.GetRequiredService<IDependencyHealth>(),
                    sp.GetRequiredService<IOptionsMonitor<TtsFallbackOptions>>(),
                    sp.GetRequiredService<ILogger<FallbackTtsSynthesizer>>(),
                    sp.GetRequiredService<TtsEngineByKindProvider>(),
                    // T148 review finding F3: the active engine's dependency name, read per render —
                    // a piper-only station's cached-health lookup and log {Engine} slot must read
                    // Piper's verdict, never absent-Kokoro's (FallbackTtsSynthesizer's own remarks).
                    () => active.DependencyName);
            })
            // Voice health read model (SPEC F99.5, F100.3, PLAN T149) — GET /api/status
            // (GenWave.Host) resolves this. Depends on the SAME IActiveVoiceEngine
            // FallbackTtsSynthesizer's factory just above reads, never on FallbackTtsSynthesizer
            // itself (resolving it would drag an IHttpClientFactory into a status read).
            .AddSingleton<VoiceHealthReader>()
            // The active engine's boot warm-up line (SPEC F219.25); the Host's VoiceEngineWarmUpService drives it.
            .AddSingleton<VoiceEngineWarmUp>()
            // The singleton every caller (TtsSegmentSource, SafeSegmentAuthor, TtsPreviewController)
            // actually resolves is NormalizingTtsSynthesizer (SPEC F68.1, STORY-185) decorating
            // FallbackTtsSynthesizer (T34) decorating ActiveEngineSynthesizer plus
            // PiperTtsSynthesizer's own fallback-hop shape — the single Normalize call site sits
            // here, not in any of those callers, and runs
            // exactly once whichever engine ultimately renders. Registered concretely ONCE and
            // exposed under BOTH seams it implements (mirrors LlmCopyWriter's
            // ISegmentCopyWriter/IPersonaPreviewWriter split) — the on-air ITtsSynthesizer and the
            // preview-only ISpeechNormalizationPreview (SPEC F68.6, STORY-186 AC2) — so the admin
            // normalize-preview endpoint reuses the exact same normalization instance the feeder
            // does, never a second parallel one.
            .AddSingleton<NormalizingTtsSynthesizer>(sp =>
                new NormalizingTtsSynthesizer(
                    sp.GetRequiredService<FallbackTtsSynthesizer>(),
                    sp.GetRequiredService<SpeechCorrectionProvider>(),
                    sp.GetRequiredService<ActivePersonaCorrectionsCache>(),
                    sp.GetRequiredService<CorrectionsFiredStats>(),
                    sp.GetRequiredService<ILogger<NormalizingTtsSynthesizer>>(),
                    sp.GetRequiredService<SoundTagRenderGate>()))
            .AddSingleton<ITtsSynthesizer>(sp => sp.GetRequiredService<NormalizingTtsSynthesizer>())
            .AddSingleton<ISpeechNormalizationPreview>(sp => sp.GetRequiredService<NormalizingTtsSynthesizer>())
            // SPEC F219.10: the admin "Hear it" on a chosen engine renders through the same normalizing body.
            .AddSingleton<INamedEngineSynthesizer, NamedEngineSynthesizer>();

        return services;
    }

    /// <summary>
    /// Safe-loop authoring (F27, STORY-078/079): SafeSegmentAuthor composes the shipped
    /// TTS/mixer/analyzer/authored-insert seams into one all-or-nothing pipeline. Registered
    /// behind <see cref="ISafeSegmentAuthor"/> so callers (the authoring endpoint, the boot seed)
    /// can be tested with a fake without exercising the real render pipeline.
    /// </summary>
    public static IServiceCollection AddGenWaveSafeSegmentAuthoring(this IServiceCollection services) =>
        services
            .AddSingleton<IAudioMixer, FfmpegAudioMixer>()
            .AddSingleton<SafeSegmentAuthor>()
            .AddSingleton<ISafeSegmentAuthor>(sp => sp.GetRequiredService<SafeSegmentAuthor>());
}
