using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using GenWave.Core.Abstractions;

namespace GenWave.Orchestration;

/// <summary>
/// Composition of the orchestration service (gitea-#243). The host wires the station's selection brain
/// with one call; a module that wants a different selection strategy overrides the
/// <see cref="INextItemProvider"/> binding after this runs.
/// </summary>
public static class OrchestrationServiceCollectionExtensions
{
    /// <summary>
    /// SEAM 1: <see cref="Orchestrator"/> is the <see cref="INextItemProvider"/> — interleaved
    /// music + TTS patter per the live cadence config. Every constructor dependency is a seam the
    /// host (or a module) has already registered: identity/scope/cadence/rotation/render-budget/
    /// boundary-bias providers, <see cref="MusicSelectionPolicy"/>, <c>IActivePersonaAccessor</c>,
    /// and the <see cref="SpeechDeferralQueue"/>/<see cref="TimeProvider"/> this method also
    /// registers — <c>ITtsSegmentSource</c> itself moved off this constructor at PLAN T534, onto
    /// <see cref="BreakRenderer"/>'s own (registered immediately below). <see cref="MusicSelectionPolicy"/> itself (F112, STORY-295) owns
    /// the pick ladder — <c>IEnvelopeProvider</c>/<see cref="IPersonaPickProvider"/>/
    /// <see cref="IRequestFulfillmentSource"/> moved with it off <see cref="Orchestrator"/>'s own
    /// constructor. <c>IMediaCatalog</c> itself is registered by <c>AddMediaLibrary</c> (GenWave.MediaLibrary),
    /// not this method — it has TWO independent consumers today: <see cref="MusicSelectionPolicy"/>'s
    /// pick ladder, and (SPEC F110.2, PLAN T232) <see cref="Orchestrator"/>'s own optional constructor
    /// parameter, for the top-of-hour StationId drain's pool-first lookup. A host that never wires
    /// <c>AddMediaLibrary</c> (no catalog available at all) leaves that parameter at its default
    /// (<see langword="null"/>) — the drain then skips the pool outright and falls straight to the
    /// templated TTS ident, same as an empty pool would.
    ///
    /// <para>
    /// <b>Handoff ceremony seams (SPEC F92.1/F190, STORY-243/457, PLAN T124/T532) — deliberately NOT
    /// registered here:</b> <see cref="HandoffCeremonyProducer"/>'s optional
    /// <c>CachingScheduleResolver</c>/<c>IPersonaStore</c>/<c>ISpeakerSnapshotSource</c> constructor
    /// parameters come from whatever the HOST wired for the format-clock feature —
    /// <c>StationSettingsHostingExtensions.AddGenWaveStationSettings</c> (GenWave.Host) registers the
    /// singleton <c>CachingScheduleResolver</c>; <c>PersonaServiceCollectionExtensions.AddPersonaStore</c>
    /// (GenWave.MediaLibrary) registers <c>IPersonaStore</c>. This method owns neither registration —
    /// a host that never calls <c>AddGenWaveStationSettings</c> (no format-clock schedule) simply
    /// leaves both parameters at their constructor default (<see langword="null"/>) rather than
    /// failing composition; <see cref="HandoffCeremonyProducer"/> then logs ONE WARN on its first unit
    /// and stays a permanent, silent-after-that no-op (the pre-F91 station shape).
    /// </para>
    ///
    /// <para>
    /// <b><see cref="IContextSettingsProvider"/> (SPEC F107.2/F107.7, STORY-297, PLAN T224) — same
    /// deliberately-not-registered-here posture:</b> the T226 <c>IOptionsMonitor</c>-backed
    /// implementation is a future Host/GenWave.Context registration, not this method's. A host that
    /// never wires one leaves <see cref="Orchestrator"/>'s constructor parameter at its default
    /// (<see langword="null"/>) — <see cref="Orchestrator"/> itself, not this method, falls back to
    /// <c>NoOpContextSettingsProvider.Instance</c> for that case (see that type's own remarks), so
    /// composition never fails either way.
    /// </para>
    /// </summary>
    public static IServiceCollection AddGenWaveOrchestration(this IServiceCollection services)
    {
        // The clock SpeechDeferralQueue reads for its default "due" and NextDue (SPEC F74.1) —
        // TryAdd so a host or test that already registers its own TimeProvider wins (mirrors
        // GenWave.Tts's own TryAddSingleton(TimeProvider.System)).
        services.TryAddSingleton(TimeProvider.System);

        // One queue per station process (SPEC F74.1/F74.2/F74.4, STORY-197): in-memory only, so a
        // restart drops it along with the rest of the process and a fresh one starts empty — no
        // persistence, no stale entry to double-air. Shared singleton so a future deferral
        // producer besides the Orchestrator's own cadence check can enqueue into the SAME
        // instance the Orchestrator drains.
        services.TryAddSingleton<SpeechDeferralQueue>();

        // The SPEC F81.6 rung-0 seam (STORY-212/213): TryAdd so a module that binds a real
        // ranker-backed IPersonaPickProvider (PLAN T64) wins over this default — until then every
        // pick is envelope-only (F81.2).
        services.TryAddSingleton<IPersonaPickProvider, NoOpPersonaPickProvider>();

        // The SPEC F87.6 fulfillment rung, one step ahead of the persona seam above (STORY-227,
        // PLAN T90): TryAdd so a host that binds the real RequestFulfillmentProvider wins over this
        // default — until then no pending request ever short-circuits a pick.
        services.TryAddSingleton<IRequestFulfillmentSource, NoOpRequestFulfillmentSource>();

        // gh-#253: the patter-duration estimation seam — one process-wide instance so the render
        // loop's observations and the boundary-fit consumer (gh-#254) read the SAME rolling history.
        // ICopyBoundsProvider is optional by design (GetService, not GetRequiredService): a host
        // that never wires AddGenWaveTts falls back to the estimator's own built-in default bound.
        // TryAdd so a module that binds a different estimator wins.
        services.TryAddSingleton<IPatterDurationEstimator>(sp =>
            new RollingPatterDurationEstimator(sp.GetService<ICopyBoundsProvider>()));

        // F112 (STORY-295, PLAN T218): the pick ladder itself — request rung, persona rung,
        // trust-but-verify, degradation ladder — TryAdd so a module that binds a different policy
        // wins; consumes the SAME IPersonaPickProvider/IRequestFulfillmentSource seams registered
        // above plus IMediaCatalog/IEnvelopeProvider from wherever the host wires those.
        // Explicit factory: MS DI ignores nullable annotations, so GetService keeps the three
        // optional seams resolving to null when a host leaves them unregistered.
        services.TryAddSingleton<MusicSelectionPolicy>(sp => new MusicSelectionPolicy(
            sp.GetRequiredService<IMediaCatalog>(),
            sp.GetRequiredService<ILogger<MusicSelectionPolicy>>(),
            sp.GetService<IEnvelopeProvider>(),
            sp.GetService<IPersonaPickProvider>(),
            sp.GetService<IRequestFulfillmentSource>()));

        // SPEC F110.1/F110.3 (STORY-301/302, PLAN T230): the settings seam
        // ClockAnchoredImagingProducer reads — both-false is the correct fail-closed default (T230
        // acceptance), not merely a placeholder. TryAdd so the Host's
        // OptionsMonitorStationImagingProvider wins once registered — mirrors GenWave.Context's own
        // IStationLocationProvider default one project over. SPEC F124.4 (PLAN T269) widens this
        // seam's OTHER reader to Orchestrator's own optional constructor parameter — the SAME
        // registration, read fresh once per unit for the live TimeAnnouncementBudgetSeconds budget.
        services.TryAddSingleton<IStationImagingSettingsProvider>(NoOpStationImagingSettingsProvider.Instance);

        // SPEC F158.3 (STORY-388, PLAN T397): the ad cadence trigger's own live knob seam — same
        // TryAdd-a-NoOp-default idiom as IStationImagingSettingsProvider immediately above. TryAdd
        // so the Host's OptionsMonitorAdCadenceProvider (registered by AddGenWaveStationOptions,
        // which always runs BEFORE this method in Program.cs) wins.
        services.TryAddSingleton<IAdCadenceProvider>(NoOpAdCadenceProvider.Instance);

        // SPEC F158.2/F158.3 (STORY-388, PLAN T397): the ad drain's own vend seam — same idiom.
        // TryAdd so GenWave.Ads' AddGenWaveAds (registered LATER in Program.cs, after this method)
        // wins with the real AdSpotPipeline.
        services.TryAddSingleton<IAdSpotVend>(NoOpAdSpotVend.Instance);

        // The top-of-hour producer itself: no NoOp-replacement semantics — nothing else ever needs a
        // different ClockAnchoredImagingProducer swapped in, so a plain AddSingleton, not TryAdd
        // (contrast MusicSelectionPolicy/IPersonaPickProvider above, both of which exist precisely so
        // something CAN override them). Called each tick by the Host's ContextTickerService
        // (PLAN T230); consumes the SAME SpeechDeferralQueue/TimeProvider this method already
        // registers plus whatever IStationClockProvider the Host wires (optional — see that
        // constructor parameter's own remarks).
        services.AddSingleton(sp => new ClockAnchoredImagingProducer(
            sp.GetRequiredService<SpeechDeferralQueue>(),
            sp.GetRequiredService<IStationImagingSettingsProvider>(),
            sp.GetRequiredService<TimeProvider>(),
            stationClock: sp.GetService<IStationClockProvider>()));

        // PLAN T522 (SPEC F188): the plan-phase seam, one process-wide instance so the Orchestrator's
        // render phase and any IBreakPlanObserver see the SAME plans. TryAdd so a module/test wins.
        // announcementSource is gated on announcementRenderer HERE, at this construction site — the
        // pre-T522 `announcementSource is {} && announcementRenderer is {}` double-seam gate
        // (Orchestrator.cs's own step 1.75) that BreakPlanner itself cannot reproduce (it has no
        // IVerbatimSegmentRenderer dependency, SPEC F188's own "no copy-writer" constraint — see
        // BreakPlanner's own remarks): a null renderer must still mean NO announcement is ever
        // claimed, not merely that a claimed one never airs.
        services.TryAddSingleton(sp => new BreakPlanner(
            sp.GetRequiredService<IActivePersonaAccessor>(),
            sp.GetRequiredService<ILogger<BreakPlanner>>(),
            sp.GetRequiredService<IRenderBudgetProvider>(),
            sp.GetRequiredService<SpeechDeferralQueue>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IStationScopeProvider>(),
            stationClock: sp.GetService<IStationClockProvider>(),
            scheduleResolver: sp.GetService<CachingScheduleResolver>(),
            contextSettings: sp.GetService<IContextSettingsProvider>() ?? NoOpContextSettingsProvider.Instance,
            catalog: sp.GetService<IMediaCatalog>(),
            imagingSettings: sp.GetService<IStationImagingSettingsProvider>() ?? NoOpStationImagingSettingsProvider.Instance,
            crosstalkPlanner: sp.GetService<CrosstalkPlanner>(),
            announcementSource: sp.GetService<IVerbatimSegmentRenderer>() is not null ? sp.GetService<IAnnouncementSource>() : null,
            voiceLister: sp.GetService<ITtsVoiceLister>(),
            adCadenceProvider: sp.GetService<IAdCadenceProvider>() ?? NoOpAdCadenceProvider.Instance,
            adSpotVend: sp.GetService<IAdSpotVend>() ?? NoOpAdSpotVend.Instance,
            personaStore: sp.GetService<IPersonaStore>(),
            speakerSnapshots: sp.GetService<ISpeakerSnapshotSource>()));

        // PLAN T532 (SPEC F190): the handoff ceremony producer, extracted off Orchestrator — TryAdd so
        // a module/test wins. Reads the SAME optional format-clock/persona/speaker-snapshot seams the
        // pre-T532 Orchestrator itself read directly (see this method's own remarks above).
        services.TryAddSingleton(sp => new HandoffCeremonyProducer(
            sp.GetRequiredService<SpeechDeferralQueue>(),
            sp.GetRequiredService<IBoundaryBiasProvider>(),
            sp.GetRequiredService<ILogger<HandoffCeremonyProducer>>(),
            scheduleResolver: sp.GetService<CachingScheduleResolver>(),
            personaStore: sp.GetService<IPersonaStore>(),
            speakerSnapshots: sp.GetService<ISpeakerSnapshotSource>()));

        // PLAN T522: the default IBreakPlanObserver binding — silence. TryAdd so a module/test that
        // wants to watch every plan (CapturingBreakPlanObserver, tests only) wins.
        services.TryAddSingleton<IBreakPlanObserver>(NoOpBreakPlanObserver.Instance);

        // PLAN T534 (SPEC F191): the render-phase seam, extracted off Orchestrator — TryAdd so a
        // module/test wins. Takes only the seams a render needs (no logger, no event sink, no
        // estimator, no buffer — see BreakRenderer's own remarks); the announcementRenderer/
        // announcementCopyWriter seams are read here exactly as Orchestrator itself used to read
        // them directly, both still optional (feature-dark whenever null).
        services.TryAddSingleton(sp => new BreakRenderer(
            sp.GetRequiredService<ITtsSegmentSource>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<IVerbatimSegmentRenderer>(),
            sp.GetService<IAnnouncementCopyWriter>()));

        // PLAN T536 (SPEC F192): the delivery-phase seam, extracted off Orchestrator — TryAdd so a
        // module/test wins. Reads the SAME IStationEventSink/IPatterDurationEstimator seams
        // Orchestrator itself used to read directly; BOTH are required constructor parameters here
        // (PLAN T536 review finding F5 — no seam on this class defaults), so this call site — not the
        // constructor — is what falls back to the NoOp sink when no module registered one, the SAME
        // fallback Orchestrator's own optional constructor parameter below still applies.
        services.TryAddSingleton(sp => new BreakDelivery(
            sp.GetRequiredService<ILogger<BreakDelivery>>(),
            sp.GetService<IStationEventSink>() ?? NoOpStationEventSink.Instance,
            sp.GetRequiredService<IPatterDurationEstimator>()));

        // The production construction site (SPEC F184.3/F184.5, STORY-451, T514). The only other
        // `new Orchestrator(` is GenWave.TestSupport's OrchestratorBuilder; Story451_ConstructionPins
        // pins the pair. A factory, not AddSingleton<INextItemProvider, Orchestrator>(): every seam is
        // read INSIDE the lambda, i.e. at first resolve of INextItemProvider, never at this call.
        // That is load-bearing — Program.cs registers IPersonaPickProvider, IRequestFulfillmentSource,
        // IStationEventSink, IContextSettingsProvider and IAdSpotVend AFTER AddGenWaveOrchestration so
        // they beat the TryAdd defaults above; a resolve-time read sees the last registration, exactly
        // as constructor injection did. Optional seams with a NoOp type coalesce to it; the other four
        // pass GetService's null through to the Orchestrator's own null handling, unchanged.
        services.AddSingleton<INextItemProvider>(sp => new Orchestrator(
            sp.GetRequiredService<IStationIdentityProvider>(),
            sp.GetRequiredService<IStationScopeProvider>(),
            sp.GetRequiredService<ICadenceProvider>(),
            sp.GetRequiredService<IRotationSettingsProvider>(),
            sp.GetRequiredService<MusicSelectionPolicy>(),
            sp.GetRequiredService<IActivePersonaAccessor>(),
            sp.GetRequiredService<ILogger<Orchestrator>>(),
            sp.GetRequiredService<SpeechDeferralQueue>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IBoundaryBiasProvider>(),
            sp.GetRequiredService<BreakPlanner>(),
            sp.GetRequiredService<HandoffCeremonyProducer>(),
            sp.GetRequiredService<BreakRenderer>(),
            sp.GetRequiredService<BreakDelivery>(),
            scheduleResolver: sp.GetService<CachingScheduleResolver>(),
            patterEstimator: sp.GetService<IPatterDurationEstimator>(),
            imagingSettings: sp.GetService<IStationImagingSettingsProvider>() ?? NoOpStationImagingSettingsProvider.Instance,
            crosstalkPlanner: sp.GetService<CrosstalkPlanner>(),
            observer: sp.GetService<IBreakPlanObserver>()));

        return services;
    }
}
