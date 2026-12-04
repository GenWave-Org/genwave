using Microsoft.Extensions.Options;
using GenWave.TalkRules;
using GenWave.Core.Abstractions;
using GenWave.Host.Announcements;
using GenWave.Host.Options;
using GenWave.Memory;
using GenWave.MediaLibrary.Station;
using GenWave.Orchestration;
using GenWave.Tts;

namespace GenWave.Host.Configuration;

/// <summary>
/// Wires everything that rides <c>ConnectionStrings:Station</c> (the <c>station_svc</c> role):
/// the settings overlay, the settings store/validator, and the persona store + live accessor.
/// </summary>
static class StationSettingsHostingExtensions
{
    /// <summary>
    /// Boot-time marker (gh-#412) a deliberately DB-free host sets to <c>true</c> — via plain
    /// configuration, e.g. <c>UseSetting</c> — to declare that the absent Station connection string
    /// is intentional, so the overlay provider skips its "no Station connection string" stderr
    /// diagnostic. Set by the SEAMS.md generator's composition snapshot
    /// (<c>SeamCompositionSnapshot</c> in GenWave.Host.Tests); a real deploy never sets it, keeping
    /// an accidentally empty connection string observable.
    /// </summary>
    public const string ExpectNoStoreKey = "Station:Settings:ExpectNoStore";

    public static WebApplicationBuilder AddGenWaveStationSettings(this WebApplicationBuilder builder)
    {
        var stationConnStr = builder.Configuration.GetConnectionString("Station") ?? string.Empty;
        var expectNoStore = builder.Configuration.GetValue<bool>(ExpectNoStoreKey);
        // Same ConnectionStrings:Library value AddMediaLibrary itself resolves (T414) — needed only
        // by AddJinglePackStore below, whose own JinglePackRepository is the first store in this
        // extension to straddle both the station_svc and library_svc roles (see that repository's
        // own remarks for why).
        var libraryConnStr = builder.Configuration.GetConnectionString("Library") ?? string.Empty;

        // ── Station settings overlay (STORY-042, Epic I) ────────────────────
        // The custom provider is registered AFTER env/appsettings so a row in station.settings wins
        // over file/env defaults. The source is created here (before builder.Build) so we can
        // register the singleton store against the same source instance — the store calls
        // source.BuiltProvider.Reload() after each write, which raises the change token for
        // IOptionsMonitor<T>.
        var stationSettingsSource = new StationSettingsConfigurationSource(stationConnStr, expectNoStore);
        builder.Configuration.AddEnvironmentVariables();   // ensure env vars are loaded before we append
        builder.Configuration.Sources.Add(stationSettingsSource);

        // Station settings store — singleton; same source the provider was built from so writes
        // can signal the live-reload change token. Factory (not instance) registration so the
        // store picks up whatever IStationEventSink binding wins once ALL extensions have run —
        // this extension executes first, before the sink is bound (gitea-#246).
        builder.Services.AddSingleton<IStationSettingsStore>(sp =>
            new StationSettingsStore(
                stationConnStr,
                stationSettingsSource,
                sp.GetRequiredService<IStationEventSink>(),
                sp.GetRequiredService<ILogger<StationSettingsStore>>()));

        // Settings validator — stateless, singleton.  Used by SettingsController.
        builder.Services.AddSingleton<SettingValidator>();

        // ── Persona store (SPEC F35.1/F35.4, STORY-120) ─────────────────────
        // Same ConnectionStrings:Station value as the settings overlay above — a dedicated
        // NpgsqlDataSource for station.persona (station_svc role), built lazily inside
        // AddPersonaStore so an empty/dev-mode connection string never blocks boot (mirrors
        // AddMediaLibrary's own lazy data-source factory); the failure only surfaces if a request
        // actually resolves IPersonaStore.
        builder.Services.AddPersonaStore(stationConnStr);

        // Card-by-id seam (SPEC F189.2, gh-#772, PLAN T525) — the narrow read GenWave.Tts's
        // SpeakerSnapshotSource needs (ISP: never the whole IPersonaStore CRUD surface). A thin
        // adapter over the SAME IPersonaStore singleton just registered above — resolving it opens
        // no connection of its own.
        builder.Services.AddSingleton<IPersonaCardByIdSource, PersonaCardByIdStore>();

        // Persona memory store (SPEC F71.4-F71.6, STORY-194) — same station_svc connection string,
        // same lazy-data-source story as AddPersonaStore just above. STORY-194 shipped this
        // registration deliberately without a Host call site ("no consumer lands with this seam");
        // the card-export route (SPEC F79.1, STORY-208, PLAN T66) is that first consumer, reading
        // authored persona_memory rows for a card's lore[].
        builder.Services.AddPersonaMemoryStore(stationConnStr, builder.Configuration);

        // Persona taste store (SPEC F82.1, F84.1-F84.3; STORY-213, PLAN T64) — same station_svc
        // connection string, same lazy-data-source story as AddPersonaStore just above. T59 shipped
        // this registration deliberately without a Host call site ("the ranker (T63) and card
        // import (T66-T69) are the first consumers"); this is that first call site. IPersonaTasteReader
        // is the narrower read-only seam PersonaRanker actually depends on (F84.2 structural) — bound
        // against the SAME singleton instance, so there is exactly one IPersonaTasteStore in the
        // container regardless of which seam a consumer asks for.
        builder.Services.AddPersonaTasteStore(stationConnStr);
        builder.Services.AddSingleton<IPersonaTasteReader>(sp => sp.GetRequiredService<IPersonaTasteStore>());

        // Persona taste ACCRUAL store (SPEC F84.1-F84.6; STORY-215, PLAN T70) — same station_svc
        // connection string. Deliberately its own registration/interface, never widening
        // IPersonaTasteStore/IPersonaTasteReader: BoothLogController.ThumbTaste is its only consumer.
        builder.Services.AddPersonaTasteAccrualStore(stationConnStr);

        // Persona import store (SPEC F79.3, F79.6; STORY-209, PLAN T67) — same station_svc
        // connection string, own lazy data source (see AddPersonaImportStore's own remarks). The
        // import route (PersonaController.Import) is its only consumer.
        builder.Services.AddPersonaImportStore(stationConnStr);

        // Utterance log (SPEC F218, STORY-532, PLAN T682) — every accepted LLM-written DJ line;
        // Memory:UtteranceRetentionDays (default 28) swept at insert. Same lazy station_svc story.
        builder.Services.AddUtteranceStore(stationConnStr, builder.Configuration);

        // Talk check log (SPEC F220.29, STORY-566, PLAN T779) — every written attempt, queued and written off the air path;
        // TalkRules:CheckRetentionDays (default 28) swept at insert. Same lazy station_svc story.
        builder.Services.AddTalkCheckLog(stationConnStr, builder.Configuration);

        // Talk-rule switch store (SPEC F220.22, F220.23, PLAN T799) — Postgres over the in-memory stand-in AddTalkRules
        // would register; Replace wins on either side of that call. Same lazy station_svc story.
        builder.Services.AddTalkRuleSwitchStore(stationConnStr);

        // Quirk selector (SPEC F218.7, STORY-533, PLAN T686) — LlmCopyWriter resolves it optionally;
        // the spend ledger comes from AddPersonaMemoryStore above.
        builder.Services.AddSingleton<IQuirkSelector, QuirkSelector>();

        // Memory recall (SPEC F218.22, STORY-539, PLAN T700) — LlmCopyWriter consumes it for the prompt.
        builder.Services.AddSingleton<IMemoryRecallSource, MemoryRecallSource>();

        // Callback breaks (SPEC F218.40-F218.45, STORY-548/550, PLAN T736) - the planner draws and writes the offer
        // row (its store is registered with the persona stores), BreakCallbacks is LlmCopyWriter's fail-open door to
        // it, and the rate is Memory:CallbacksPerHour read live. The writer resolves BreakCallbacks optionally.
        builder.Services
            .AddOptions<MemoryCallbackOptions>().BindConfiguration(MemoryCallbackOptions.Section).Services
            .AddSingleton<ICallbackRate, OptionsMonitorCallbackRate>()
            .AddSingleton<ICallbackPlanner, CallbackPlanner>()
            .AddSingleton<BreakCallbacks>()
            .AddSingleton<IBreakCallbacks>(provider => provider.GetRequiredService<BreakCallbacks>()); // the strict door the callbacks rule takes (T797)

        // Repetition check (SPEC F218.11, STORY-534, PLAN T693) — pure; LlmCopyWriter resolves it
        // optionally and runs it after the truth gate, memory on or off.
        builder.Services.AddSingleton<IRepetitionCheck, RepetitionCheck>();

        // Tagline ledger (SPEC F218.30–.31, STORY-543, PLAN T713) — pure; LlmCopyWriter resolves it
        // optionally and evaluates it on air only (absent = no taglines).
        builder.Services.AddSingleton<ITaglineLedger, TaglineLedger>();

        // Sentence trimmer (SPEC F218.35, STORY-545, PLAN T714) — pure; LlmCopyWriter resolves it optionally
        // and cuts the repeated sentences before it re-asks (absent = always re-ask).
        builder.Services.AddSingleton<ISentenceTrimmer, SentenceTrimmer>();

        // Format-clock schedule store + resolver (SPEC F91.1, F91.3; STORY-240/241, PLAN T118-T120) —
        // same station_svc connection string as every registration above; station.segment_schedule
        // lives in the same schema. ScheduleRepository ships dark since T118 (AddScheduleStore itself
        // registers no consumer); this is the first Host call site.
        builder.Services.AddScheduleStore(stationConnStr);

        // Dated-specials store (SPEC F120.1, STORY-317, PLAN T258-T260) — same station_svc connection
        // string as every registration above; station.schedule_special lives in the same schema.
        // SpecialsRepository shipped dark at T258; SpecialsController (PLAN T259) made this store's
        // FIRST Host call site (author/list/delete a special through the Admin UI). CachingScheduleResolver
        // just below is the SECOND — and the one that makes a written special actually shadow the
        // weekly grid live, on the production feeder tick, rather than remain authoring-surface-only
        // (see that type's own class remarks for the caching/invalidation design).
        builder.Services.AddScheduleSpecialStore(stationConnStr);

        // CachingScheduleResolver MUST be a singleton — its constructor subscribes to
        // IScheduleStore.WeekChanged, (PLAN T260) IScheduleSpecialStore.SpecialsChanged, and (PLAN T360
        // review HIGH-1) IShowStore.ShowChanged, never unsubscribing from any of the three (no
        // IDisposable), so a scoped/transient registration would leak one subscription (and all three
        // wrapped store references) per instance created (T119 review F6, T119's own class remarks).
        // IShowStore is resolved here via GetService (the nullable showStore
        // parameter has no default; production never sees null — AddShowStore below registers a real
        // one regardless of registration ORDER, since DI resolves constructor parameters lazily at
        // first use, long after every Add* call in this method has already run). ScheduleResolver
        // itself is a pure (snapshot, specials, wall clock) function with no state of its own — plain
        // AddSingleton is enough, no lifetime hazard either way.
        // IStationClockProvider is optional (null = the process zone); GetService, not auto-activation,
        // because MS DI ignores the nullable annotation on a required parameter.
        builder.Services.AddSingleton(sp => new ScheduleResolver(
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IStationDefaultEnvelopeSource>(),
            sp.GetService<IStationClockProvider>()));
        builder.Services.AddSingleton(sp => new CachingScheduleResolver(
            sp.GetRequiredService<IScheduleStore>(),
            sp.GetRequiredService<ScheduleResolver>(),
            sp.GetRequiredService<IScheduleSpecialStore>(),
            sp.GetService<IShowStore>()));

        // OnAirPersonaAccessor (SPEC F35.2, F35.5, F91.5; STORY-241/242, PLAN T120): the ONE seam the
        // Orchestrator and the preview/status endpoints read the live on-air persona through — now
        // re-backed by CachingScheduleResolver instead of Station:Persona:ActiveId (retired, F91.5).
        // Never throws (WARN + null on any miss) — same contract the retired ActivePersonaAccessor
        // carried.
        builder.Services.AddSingleton<IActivePersonaAccessor, OnAirPersonaAccessor>();

        // Booth log (SPEC F72.1-F72.3, STORY-195): same station_svc connection string as the
        // settings overlay/persona store above — station.booth_log lives in the same schema. Adds
        // the store (IBoothLogAppender/IBoothLogReader), the queue, and the drain hosted service;
        // AddGenWavePlayout composes BoothLogWriter (IBoothLogEventConsumer) into the host's ONE
        // IStationEventSink binding.
        builder.Services.AddBoothLog(stationConnStr, builder.Configuration);

        // Request store (SPEC F87, STORY-224, PLAN T86): same station_svc connection string as
        // every other registration above — station.request lives in the same schema. Read directly
        // from configuration here (`.Get<RequestsOptions>()`, not IOptions<RequestsOptions>):
        // GenWave.MediaLibrary cannot reference GenWave.Host's options types, and this runs before
        // the DI container is built, so RequestRepository's ctor takes WishRetentionHours as a
        // plain already-resolved value instead (see RequestRepository's own remarks). The separate
        // `.AddOptions<RequestsOptions>()...ValidateOnStart()` call in Program.cs is what a future
        // T87/T88 IOptionsMonitor<RequestsOptions> consumer (WishMaxLength, the throttle knobs)
        // reads live from — this line only needs the one field early.
        var requestsOptions = builder.Configuration.GetSection(RequestsOptions.Section).Get<RequestsOptions>()
            ?? new RequestsOptions();
        builder.Services.AddRequestStore(stationConnStr, requestsOptions.WishRetentionHours);

        // Owner theme store (SPEC F103.7, STORY-271, PLAN T181) — same station_svc connection
        // string as every registration above; station.theme lives in the same schema.
        // ThemeRepository ships dark since T181 (AddThemeStore itself registers no consumer):
        // ThemeCatalog (T182) and the theme import route (T184) are the first Host call sites.
        builder.Services.AddThemeStore(stationConnStr);

        // Font pack store (SPEC F104, STORY-282, PLAN T198) — same station_svc connection string as
        // every registration above; station.font_pack(+_face) lives in the same schema.
        // FontPackRepository shipped dark at T198 (AddFontPackStore itself registered no consumer):
        // FontPackController's install route (PLAN T199) is the first Host call site.
        builder.Services.AddFontPackStore(stationConnStr);

        // Show store (SPEC F115.1, STORY-305, PLAN T239) — same station_svc connection string as
        // every registration above; station.show lives in the same schema. ShowRepository shipped
        // dark at T239 (AddShowStore itself registers no consumer): ShowsController (PLAN T240) is
        // the first Host call site.
        builder.Services.AddShowStore(stationConnStr);

        // The visual layer's four stores (SPEC F128-F131, STORY-332/333/337/339, PLAN T290) — same
        // station_svc connection string as every registration above; station.persona_avatar,
        // station.avatar_pack(+_item), station.icon_pack, and station.station_image all live in the
        // same schema. Every one of these four repositories ships dark at T290 (none of these Add*
        // calls registers a consumer): PersonaAvatarController (T295), AvatarPackController (T293),
        // IconPackController (T303), and StationImageController (T307) are their respective first
        // Host call sites — the same "seam before consumer" way station.theme (T181) and
        // station.font_pack (T198) shipped just above.
        builder.Services.AddPersonaAvatarStore(stationConnStr);
        builder.Services.AddAvatarPackStore(stationConnStr);
        builder.Services.AddIconPackStore(stationConnStr);
        builder.Services.AddStationImageStore(stationConnStr);

        // Announcement store (SPEC F143, STORY-357, PLAN T337) — same station_svc connection string
        // as every registration above; station.announcement lives in the same schema.
        // AnnouncementRepository shipped dark at T337, keyed on its own concrete type (no seam yet);
        // PLAN T339 gave it its first Host call site (AnnouncementsController) AND its first seam
        // (IAnnouncementStore) in the same task — see AnnouncementServiceCollectionExtensions' own
        // remarks for why this registration now keys on the interface like every sibling above.
        //
        // The vend-only IAnnouncementSource seam (SPEC F144.1, PLAN T341) is registered in the SAME
        // call (T341 review finding F9 — folded from a separate AddAnnouncementSource call that had
        // to run AFTER this one, a call-order hazard nothing enforced). Announcements do not depend on
        // Station:SpectatorMode (gh-#958): the LAN listener page's audience is the house itself.
        builder.Services.AddAnnouncementStore(stationConnStr);

        // The ad spot lifecycle store + brief store (SPEC F159.1, F159.2, F162.2; STORY-389; PLAN
        // T398) — same station_svc connection string as every registration above;
        // station.ad_spot/station.ad_brief live in the same schema. Both ship dark at T398 (neither
        // Add* call registers a consumer): PLAN T400-T403's writer/render/worker/API tasks are the
        // first Host call sites — the same "seam before consumer" way station.show (T239) and the
        // visual layer's four stores (T290) shipped above.
        builder.Services.AddAdSpotStore(stationConnStr);
        builder.Services.AddAdBriefStore(stationConnStr);

        // The sponsor store (SPEC F171; STORY-406; PLAN T432) — same station_svc connection string as
        // every registration above; station.sponsor lives in the same schema. NOT dark at registration
        // (round-3 finding R4 — corrects this comment's own former "no Host consumer yet" claim, which
        // was already untrue by the time round 3 landed): AdsController and AdBriefsController both
        // resolve an owner sponsor via ISponsorStore.FindOrCreateOwnerAsync on their own Create/Update
        // routes, and AdPackController resolves every manifest brand via
        // ISponsorStore.UpsertPackSponsorsAsync on install — three real Host call sites, live in THIS
        // same task. PLAN T434's SponsorsController (list/detail/pause/delete) is still owed, but is a
        // FOURTH consumer, not the first.
        builder.Services.AddSponsorStore(stationConnStr);

        // Voice pack store (SPEC F164.5/F164.6/F166.4; STORY-395/396/398/401; PLAN T413) — same
        // station_svc connection string as every registration above; station.voice_pack(+_voice)
        // lives in the same schema. VoicePackRepository shipped dark up to this point (no consumer
        // yet): VoicePackController's install/uninstall routes (PLAN T413, this same task) are the
        // first Host call site — the same "seam before consumer" way station.font_pack (T198) and
        // the ad-spot/brief stores just above shipped.
        builder.Services.AddVoicePackStore(stationConnStr);

        // Voice clip store (SPEC F219.12; STORY-557; PLAN T756) — station.voice_clip, same station_svc connection.
        builder.Services.AddVoiceClipStore(stationConnStr);

        // Jingle pack store (SPEC F165.2/F165.5/F165.6; STORY-399/401; PLAN T414) — the ONE store in
        // this extension needing both connection strings: station.jingle_pack lives in station_svc,
        // its asset rows are library.media rows in library_svc, and the two roles share no grant
        // (JinglePackRepository's own remarks). JinglePackController's install/uninstall routes (this
        // same task) are the first Host call site — the same "seam before consumer" ordering the
        // voice-pack store above just followed.
        builder.Services.AddJinglePackStore(stationConnStr, libraryConnStr);

        // Schema journal reader (SPEC F211.4, STORY-484, PLAN T592) — same station_svc connection
        // string as every registration above; station.schema_migration lives in the same schema.
        // SchemaJournalRepository ships dark at T592 (AddSchemaJournal itself registers no consumer):
        // PLAN T593's SchemaVersionDriftHostedService is the consumer, reading it once at boot;
        // /api/status never queries the journal itself, only SchemaVersionDriftHostedService's own
        // recorded result on SchemaVersionStatus.
        builder.Services.AddSchemaJournal(stationConnStr);

        return builder;
    }
}
