# SEAMS.md

> **Generated. Never hand-edit.** Produced by `tools/SeamIndexGenerator` from the ACTUAL
> DI registrations GenWave.Host's composition root (`Program.cs`) builds — every seam below
> was resolved from a live `IServiceCollection`/`IServiceProvider`
> (`WebApplicationFactory<Program>`, no Kestrel, no Postgres/Liquidsoap/Kokoro/Ollama/Icecast
> reached), never re-typed by hand. Regenerate: `dotnet run --project tools/SeamIndexGenerator --configuration Release`.
> Regenerated and byte-diffed by CI (SPEC F105.6, `tools/check-seam-index.sh`) — a new or
> changed seam shipped without a regenerated index is a red check.
>
> **Check this file before adding a seam** — extend or decorate an existing port before
> minting a near-duplicate.
>
> **Scope & method.** One row per GenWave.* interface port the composition root registers —
> port → default adapter → binding site, grouped by section below. "Binding site" is the
> PROJECT that owns the effective (last-registered) adapter, not the specific `Add*` call:
> nothing on a `ServiceDescriptor` records which extension method added it, so per-registration
> attribution is impractical — this generator attributes honestly at project granularity
> instead of guessing. The Adapter/Lifetime columns are always the port's LAST registration —
> what a plain `IServiceProvider.GetService<T>()` call actually returns. A port registered
> more than once also lists every earlier registration in its Notes column, honestly labeled
> "also registered" rather than "overridden": nothing on a `ServiceDescriptor` records whether
> a later registration is a `TryAdd`-default override (single-resolve wins, e.g.
> `IPersonaPickProvider`) or one leg of a fan-out consumed via `IEnumerable<T>`/`GetServices<T>()`
> where every registration stays active (e.g. `IDependencyProbe`'s three health probes) — read
> the call site to tell which.
>
> **Decorators.** Notes also lists "wraps: ..." where a decorator chain is mechanically
> derivable — a constructor parameter typed as a CONCRETE class implementing the same port
> (e.g. `DegradationGatedCopyWriter`'s `ISegmentCopyWriter` wraps both `LlmCopyWriter` and
> `TemplateCopyWriter` directly). It is NOT always derivable: `ITtsSynthesizer` is a real,
> three-deep chain (`NormalizingTtsSynthesizer` wraps `FallbackTtsSynthesizer` wraps
> Kokoro/Piper) that this generator cannot see past — every hop there is an INTERFACE-typed
> constructor parameter (`ITtsSynthesizer inner`/`primary`) whose actual concrete argument is
> chosen inside a hand-written factory closure, not reflectable metadata. `ITtsVoiceLister`
> (`CachedVoiceLister` wrapping Kokoro) has the identical shape. A row with no "wraps:" note
> may still be layered — read `TtsServiceCollectionExtensions.cs`'s own registration comments
> (and its siblings) for the ground truth a generator this size cannot fully mechanize.
>
> Enumerated under this repo's `Development` environment defaults
> (`appsettings.Development.json`) plus a placeholder `ConnectionStrings:Library` — the same
> minimal, DB-free config `GenWave.Host.Tests` already proves is enough for the composition
> root to build cleanly. Program.cs registers its whole graph unconditionally (no
> environment- or flag-gated `Add*` branch exists today), so nothing is known to be missing
> from this map for that reason.
>
> **190 seams across 10 projects.**

## GenWave.Ads (4 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IAdSpotSource` | `GenWave.Ads.LibraryAdSpotSource` | Singleton | — |
| `GenWave.Core.Abstractions.IAdSpotVend` | `GenWave.Ads.AdSpotPipeline` | Singleton | also registered: `GenWave.Core.Abstractions.NoOpAdSpotVend` (GenWave.Core) |
| `GenWave.Core.TalkRules.ITalkSnapshotSource<GenWave.Ads.AdSnapshotInput>` | `GenWave.Ads.AdSnapshotSource` | Singleton | — |
| `GenWave.Tts.IAdRulesFlow` | `GenWave.Ads.AdRulesFlow` | Singleton | — |

## GenWave.Context (2 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IContextPatterFactSource` | `GenWave.Context.ContextPipeline` | Singleton | also registered: `GenWave.Core.Abstractions.NoOpContextPatterFactSource` (GenWave.Core) |
| `GenWave.Core.Abstractions.IContextProvider` | `GenWave.Context.History.HistoryContextProvider` | Singleton | also registered: `GenWave.Context.Weather.WeatherContextProvider` (GenWave.Context) |

## GenWave.Core (1 seam)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IAppVersion` | `GenWave.Core.AppVersion` | Singleton | — |

## GenWave.Host (42 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IAdCadenceProvider` | `GenWave.Host.Options.OptionsMonitorAdCadenceProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IAudiencePostureProvider` | `GenWave.Host.Options.OptionsMonitorAudiencePostureProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IBoundaryBiasProvider` | `GenWave.Host.Options.OptionsMonitorBoundaryBiasProvider` | Singleton | — |
| `GenWave.Core.Abstractions.ICadenceProvider` | `GenWave.Host.Options.OptionsMonitorCadenceProvider` | Singleton | — |
| `GenWave.Core.Abstractions.ICallbackRate` | `GenWave.Host.Options.OptionsMonitorCallbackRate` | Singleton | — |
| `GenWave.Core.Abstractions.IContextCacheRootProvider` | `GenWave.Host.Options.OptionsMonitorContextCacheRootProvider` | Singleton | also registered: `GenWave.Core.Abstractions.NoOpContextCacheRootProvider` (GenWave.Core) |
| `GenWave.Core.Abstractions.IContextSettingsProvider` | `GenWave.Host.Options.ConfigurationContextSettingsProvider` | Singleton | — |
| `GenWave.Core.Abstractions.ICrosstalkScopeProvider` | `GenWave.Host.Options.OptionsMonitorCrosstalkScopeProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IFileActionPlanTokens` | `GenWave.Host.Api.DataProtectionFileActionPlanTokens` | Singleton | — |
| `GenWave.Core.Abstractions.ILifeExtractionSwitch` | `GenWave.Host.Options.OptionsMonitorLifeExtractionSwitch` | Singleton | — |
| `GenWave.Core.Abstractions.ILiquidsoapControl` | `GenWave.Host.Engine.AnnouncementPushRecorder` | Singleton | — |
| `GenWave.Core.Abstractions.IListenerStatsSource` | `GenWave.Host.Stats.IcecastListenerStatsSource` | Singleton | — |
| `GenWave.Core.Abstractions.ILlmBatchGate` | `GenWave.Host.Enrichment.LlmBatchGate` | Singleton | — |
| `GenWave.Core.Abstractions.IOnAirRenderSignal` | `GenWave.Host.Playout.OnAirRenderGate` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaCardByIdSource` | `GenWave.Host.Configuration.PersonaCardByIdStore` | Singleton | — |
| `GenWave.Core.Abstractions.IRequestOverrideEnvelopeProvider` | `GenWave.Host.Options.OptionsMonitorRequestOverrideEnvelopeProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IRotationSettingsProvider` | `GenWave.Host.Options.OptionsMonitorRotationSettingsProvider` | Singleton | — |
| `GenWave.Core.Abstractions.ISafeScopeProvider` | `GenWave.Host.Options.OptionsMonitorSafeScopeProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IShowPatterCadenceProvider` | `GenWave.Host.Options.OptionsMonitorShowPatterCadenceProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IStationClockProvider` | `GenWave.Host.Options.OptionsMonitorStationClockProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IStationDefaultEnvelopeSource` | `GenWave.Host.Options.OptionsMonitorStationDefaultEnvelopeSource` | Singleton | — |
| `GenWave.Core.Abstractions.IStationEventSink` | `GenWave.Host.Playout.CompositeStationEventSink` | Singleton | also registered: `GenWave.Core.Abstractions.NoOpStationEventSink` (GenWave.Abstractions) |
| `GenWave.Core.Abstractions.IStationIdentityProvider` | `GenWave.Host.Options.OptionsMonitorStationIdentityProvider` | Singleton | — |
| `GenWave.Core.Abstractions.IStationImagingSettingsProvider` | `GenWave.Host.Options.OptionsMonitorStationImagingProvider` | Singleton | also registered: `GenWave.Core.Abstractions.NoOpStationImagingSettingsProvider` (GenWave.Core) |
| `GenWave.Core.Abstractions.IStationLocationProvider` | `GenWave.Host.Options.OptionsMonitorStationLocationProvider` | Singleton | also registered: `GenWave.Core.Abstractions.NoOpStationLocationProvider` (GenWave.Core) |
| `GenWave.Core.Abstractions.IStationScopeProvider` | `GenWave.Host.Options.OptionsMonitorStationScopeProvider` | Singleton | — |
| `GenWave.Host.Auth.IAnnounceTokenStore` | `GenWave.Host.Auth.AnnounceTokenStore` | Singleton | — |
| `GenWave.Host.Catalog.ICatalogPersonaAvatarInstaller` | `GenWave.Host.Catalog.CatalogPersonaAvatarInstaller` | Singleton | — |
| `GenWave.Host.Configuration.IChoiceCatalog` | `GenWave.Host.Configuration.TimezoneChoiceCatalog` | Singleton | also registered: `GenWave.Host.Configuration.ShowChoiceCatalog` (GenWave.Host) |
| `GenWave.Host.Configuration.IChoiceProbe` | `GenWave.Host.Configuration.TtsVoiceChoiceProbe` | Singleton | also registered: `GenWave.Host.Configuration.LlmModelChoiceProbe` (GenWave.Host) |
| `GenWave.Host.Configuration.ISettingChoiceResolver` | `GenWave.Host.Configuration.SettingChoiceResolver` | Singleton | — |
| `GenWave.Host.Configuration.IStationSettingsStore` | `GenWave.Host.Configuration.StationSettingsStore` | Singleton | — |
| `GenWave.Host.Engine.IEngineTuningReader` | `GenWave.Host.Engine.LiquidsoapTuningReader` | Singleton | — |
| `GenWave.Host.Engine.IEngineUptimeReader` | `GenWave.Host.Engine.LiquidsoapUptimeReader` | Singleton | — |
| `GenWave.Host.Images.IImageProcessRunner` | `GenWave.Host.Images.FfmpegImageProcessRunner` | Singleton | — |
| `GenWave.Host.Playout.IAiringTokenResolver` | `GenWave.Host.Playout.AiringTokenRing` | Singleton | — |
| `GenWave.Host.Pronunciations.IRespellOracle` | `GenWave.Host.Pronunciations.EspeakRespellOracle` | Singleton | — |
| `GenWave.Host.Seeding.ISafeContentLedger` | `GenWave.Host.Seeding.SafeContentLedger` | Singleton | — |
| `GenWave.Host.Seeding.ISafeLoopSeedMarkerStore` | `GenWave.Host.Seeding.SafeLoopSeedMarkerStore` | Singleton | — |
| `GenWave.Host.Seeding.ISeedRowFinder` | `GenWave.Host.Seeding.SeedRowFinder` | Singleton | — |
| `GenWave.Host.Seeding.IStaleVoiceItemsReader` | `GenWave.Host.Seeding.StaleVoiceItemsReader` | Singleton | — |
| `GenWave.Host.Voices.IVoiceClipUsageReader` | `GenWave.Host.Voices.VoiceClipUsageReader` | Singleton | — |

## GenWave.Loudness (5 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IAudioMixer` | `GenWave.Loudness.FfmpegAudioMixer` | Singleton | — |
| `GenWave.Core.Abstractions.IBpmAnalyzer` | `GenWave.Loudness.AubioBpmAnalyzer` | Singleton | — |
| `GenWave.Core.Abstractions.ICueAnalyzer` | `GenWave.Loudness.FfmpegCueAnalyzer` | Singleton | — |
| `GenWave.Core.Abstractions.IEnergyAnalyzer` | `GenWave.Loudness.FfmpegEnergyAnalyzer` | Singleton | — |
| `GenWave.Core.Abstractions.ILoudnessAnalyzer` | `GenWave.Loudness.FfmpegLoudnessAnalyzer` | Singleton | — |

## GenWave.MediaLibrary (81 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IAdAudioReferences` | `GenWave.MediaLibrary.Station.AdSpotRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdBedPool` | `GenWave.MediaLibrary.Catalog.AdBedPoolRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdBriefStore` | `GenWave.MediaLibrary.Station.AdBriefRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdSpotStateCounter` | `GenWave.MediaLibrary.Station.AdSpotRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdSpotStore` | `GenWave.MediaLibrary.Station.AdSpotRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdminLibraryWrite` | `GenWave.MediaLibrary.Catalog.AdminLibraryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdminMediaLookup` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdminMediaQuery` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdminMediaReenrichment` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAdminMediaWrite` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAnnouncementLifecycle` | `GenWave.MediaLibrary.Station.AnnouncementRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAnnouncementSource` | `GenWave.MediaLibrary.Station.AnnouncementRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAnnouncementStore` | `GenWave.MediaLibrary.Station.AnnouncementRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IArtworkTokenStore` | `GenWave.MediaLibrary.Catalog.ArtworkTokenRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAuthoredCatalogWriter` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAuthoredMediaSweep` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IAvatarPackStore` | `GenWave.MediaLibrary.Station.AvatarPackRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IBoothLogAppender` | `GenWave.MediaLibrary.Station.BoothLogRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IBoothLogEventConsumer` | `GenWave.MediaLibrary.Station.BoothLogWriter` | Singleton | — |
| `GenWave.Core.Abstractions.IBoothLogReader` | `GenWave.MediaLibrary.Station.BoothLogRepository` | Singleton | — |
| `GenWave.Core.Abstractions.ICallbackRateReader` | `GenWave.MediaLibrary.Station.CallbackRateRepository` | Singleton | — |
| `GenWave.Core.Abstractions.ICallbackStore` | `GenWave.MediaLibrary.Station.CallbackStore` | Singleton | — |
| `GenWave.Core.Abstractions.IDeadFileReporter` | `GenWave.MediaLibrary.Garden.DeadFileReporter` | Singleton | — |
| `GenWave.Core.Abstractions.IEpisodeStore` | `GenWave.MediaLibrary.Station.PersonaMemoryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IExplicitClassifier` | `GenWave.MediaLibrary.ExplicitClassification.OllamaExplicitClassifier` | Singleton | — |
| `GenWave.Core.Abstractions.IFileActionExecutor` | `GenWave.MediaLibrary.Garden.FileActions.FileActionExecutor` | Singleton | — |
| `GenWave.Core.Abstractions.IFileActionPlanner` | `GenWave.MediaLibrary.Garden.FileActions.FileActionPlanner` | Singleton | — |
| `GenWave.Core.Abstractions.IFileActionSubjectReader` | `GenWave.MediaLibrary.Garden.FileActions.FileActionRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IFileSystemProbe` | `GenWave.MediaLibrary.Garden.FileActions.FileSystemProbe` | Singleton | — |
| `GenWave.Core.Abstractions.IFileTagReader` | `GenWave.MediaLibrary.Garden.FileActions.FileTagReader` | Singleton | — |
| `GenWave.Core.Abstractions.IFontPackStore` | `GenWave.MediaLibrary.Station.FontPackRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IGardenerPass` | `GenWave.MediaLibrary.Garden.ShelfDustGardenerPass` | Singleton | also registered: `GenWave.MediaLibrary.Garden.DeadFileGardenerPass` (GenWave.MediaLibrary), `GenWave.MediaLibrary.Garden.NearDuplicateGardenerPass` (GenWave.MediaLibrary), `GenWave.MediaLibrary.Garden.StaleMetadataGardenerPass` (GenWave.MediaLibrary), `GenWave.MediaLibrary.Garden.UnreachableGardenerPass` (GenWave.MediaLibrary) |
| `GenWave.Core.Abstractions.IIconPackStore` | `GenWave.MediaLibrary.Station.IconPackRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IJinglePackStore` | `GenWave.MediaLibrary.Station.JinglePackRepository` | Singleton | — |
| `GenWave.Core.Abstractions.ILibraryRepository` | `GenWave.MediaLibrary.Catalog.LibraryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.ILifeStore` | `GenWave.MediaLibrary.Station.PersonaMemoryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMediaCatalog` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMediaExplicitOverride` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMediaLibraryMembership` | `GenWave.MediaLibrary.Catalog.MediaLibraryMembershipRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMediaPurge` | `GenWave.MediaLibrary.Catalog.MediaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMediaRating` | `GenWave.MediaLibrary.Catalog.MediaRatingRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMediaRotationSink` | `GenWave.MediaLibrary.Garden.MediaRotationRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMemoryRecallStore` | `GenWave.MediaLibrary.Station.PersonaMemoryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IMoodTagger` | `GenWave.MediaLibrary.Mood.OllamaMoodTagger` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaAvatarStore` | `GenWave.MediaLibrary.Station.PersonaAvatarRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaImportStore` | `GenWave.MediaLibrary.Station.PersonaImportRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaMemory` | `GenWave.MediaLibrary.Station.PersonaMemoryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaMemoryAdmin` | `GenWave.MediaLibrary.Station.PersonaMemoryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaStore` | `GenWave.MediaLibrary.Station.PersonaRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaTasteAccrualStore` | `GenWave.MediaLibrary.Station.PersonaTasteAccrualRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaTasteReader` | `GenWave.MediaLibrary.Station.PersonaTasteRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaTasteStore` | `GenWave.MediaLibrary.Station.PersonaTasteRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IQuirkSpendLedger` | `GenWave.MediaLibrary.Station.PersonaMemoryRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IRepeatNumbersReader` | `GenWave.MediaLibrary.Station.RepeatNumbersRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IRepeatStockLineReader` | `GenWave.MediaLibrary.Station.RepeatStockLineRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IRequestCatalogProbe` | `GenWave.MediaLibrary.Catalog.RequestCatalogProbeRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IRequestStore` | `GenWave.MediaLibrary.Station.RequestRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IRotFindingStore` | `GenWave.MediaLibrary.Garden.RotFindingRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IScanGate` | `GenWave.MediaLibrary.Scan.ScanGate` | Singleton | — |
| `GenWave.Core.Abstractions.IScheduleSpecialStore` | `GenWave.MediaLibrary.Station.SpecialsRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IScheduleStore` | `GenWave.MediaLibrary.Station.ScheduleRepository` | Singleton | — |
| `GenWave.Core.Abstractions.ISchemaJournal` | `GenWave.MediaLibrary.Station.SchemaJournalRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IShowImagingScope` | `GenWave.MediaLibrary.Catalog.ShowImagingScopeRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IShowStore` | `GenWave.MediaLibrary.Station.ShowRepository` | Singleton | — |
| `GenWave.Core.Abstractions.ISponsorStore` | `GenWave.MediaLibrary.Station.SponsorRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IStaleAdSpotCounter` | `GenWave.MediaLibrary.Station.AdSpotRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IStationImageStore` | `GenWave.MediaLibrary.Station.StationImageRepository` | Singleton | — |
| `GenWave.Core.Abstractions.ITalkDroppedLateReader` | `GenWave.MediaLibrary.Station.TalkDroppedLateRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IThemeStore` | `GenWave.MediaLibrary.Station.ThemeRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IThumbStore` | `GenWave.MediaLibrary.Garden.MediaThumbRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IUtteranceStore` | `GenWave.MediaLibrary.Station.UtteranceRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IVoiceClipStore` | `GenWave.MediaLibrary.Station.VoiceClipRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IVoicePackStore` | `GenWave.MediaLibrary.Station.VoicePackRepository` | Singleton | — |
| `GenWave.Core.Abstractions.IYearLookup` | `GenWave.MediaLibrary.YearLookup.MusicBrainzYearLookup` | Singleton | — |
| `GenWave.Core.TalkRules.IOpenerHistory` | `GenWave.MediaLibrary.Station.OpenerHistoryRepository` | Singleton | — |
| `GenWave.Core.TalkRules.IOriginalYearReader` | `GenWave.MediaLibrary.Catalog.OriginalYearRepository` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkCheckLog` | `GenWave.MediaLibrary.Station.TalkCheckLog` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkCheckStore` | `GenWave.MediaLibrary.Station.TalkCheckRepository` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkFlagReader` | `GenWave.MediaLibrary.Station.TalkCheckRepository` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkRuleSwitches` | `GenWave.MediaLibrary.Station.TalkRuleSwitchRepository` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkWordChanges` | `GenWave.MediaLibrary.Station.TalkWordChangesRepository` | Singleton | — |

## GenWave.Memory (6 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.ICallbackPlanner` | `GenWave.Memory.CallbackPlanner` | Singleton | — |
| `GenWave.Core.Abstractions.ILifeExtractor` | `GenWave.Memory.LifeExtractionService` | Singleton | — |
| `GenWave.Core.Abstractions.IMemoryRecallSource` | `GenWave.Memory.MemoryRecallSource` | Singleton | — |
| `GenWave.Core.Abstractions.IQuirkSelector` | `GenWave.Memory.QuirkSelector` | Singleton | — |
| `GenWave.Core.Abstractions.IRepetitionCheck` | `GenWave.Memory.RepetitionCheck` | Singleton | — |
| `GenWave.Core.Abstractions.ITaglineLedger` | `GenWave.Memory.TaglineLedger` | Singleton | — |

## GenWave.Orchestration (10 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IActivePersonaAccessor` | `GenWave.Orchestration.OnAirPersonaAccessor` | Singleton | — |
| `GenWave.Core.Abstractions.IEnvelopeProvider` | `GenWave.Orchestration.ScheduleEnvelopeProvider` | Singleton | — |
| `GenWave.Core.Abstractions.INextItemProvider` | `GenWave.Orchestration.Orchestrator` | Singleton | — |
| `GenWave.Core.Abstractions.IOnAirSnapshotSource` | `GenWave.Orchestration.CachingScheduleResolver` | Singleton | — |
| `GenWave.Core.Abstractions.IPatterDurationEstimator` | `GenWave.Orchestration.RollingPatterDurationEstimator` | Singleton | — |
| `GenWave.Core.Abstractions.IShowFlavorLineSource` | `GenWave.Orchestration.ShowFlavorLineGate` | Singleton | — |
| `GenWave.Orchestration.IBreakPlanObserver` | `GenWave.Orchestration.NoOpBreakPlanObserver` | Singleton | — |
| `GenWave.Orchestration.IPersonaPickProvider` | `GenWave.Orchestration.RankerPersonaPickProvider` | Singleton | also registered: `GenWave.Orchestration.NoOpPersonaPickProvider` (GenWave.Orchestration) |
| `GenWave.Orchestration.IRandomSource` | `GenWave.Orchestration.SystemRandomSource` | Singleton | — |
| `GenWave.Orchestration.IRequestFulfillmentSource` | `GenWave.Orchestration.RequestFulfillmentProvider` | Singleton | also registered: `GenWave.Orchestration.NoOpRequestFulfillmentSource` (GenWave.Orchestration) |

## GenWave.TalkRules (9 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.TalkRules.ITalkRule` | `GenWave.TalkRules.YearsBelongRule` | Singleton | also registered: `GenWave.TalkRules.CallbacksRule` (GenWave.TalkRules), `GenWave.TalkRules.CatchphraseLimitsRule` (GenWave.TalkRules), `GenWave.TalkRules.CleanLanguageRule` (GenWave.TalkRules), `GenWave.TalkRules.DayAndTimeRule` (GenWave.TalkRules), `GenWave.TalkRules.FitsTimeRule` (GenWave.TalkRules), `GenWave.TalkRules.NeverMentionRule` (GenWave.TalkRules), `GenWave.TalkRules.NextSongRule` (GenWave.TalkRules), `GenWave.TalkRules.OfferedFactsRule` (GenWave.TalkRules), `GenWave.TalkRules.OtherBrandsRule` (GenWave.TalkRules), `GenWave.TalkRules.OverusedWordsRule` (GenWave.TalkRules), `GenWave.TalkRules.OwnerMessageRule` (GenWave.TalkRules), `GenWave.TalkRules.PhoneNumberRule` (GenWave.TalkRules), `GenWave.TalkRules.RepeatPhrasesRule` (GenWave.TalkRules), `GenWave.TalkRules.SelfNameRule` (GenWave.TalkRules), `GenWave.TalkRules.ShowFlavourRule` (GenWave.TalkRules), `GenWave.TalkRules.SignInSpacingRule` (GenWave.TalkRules), `GenWave.TalkRules.StationDetailsRule` (GenWave.TalkRules), `GenWave.TalkRules.VariedOpenersRule` (GenWave.TalkRules), `GenWave.TalkRules.VaryTasteRule` (GenWave.TalkRules) |
| `GenWave.Core.TalkRules.ITalkRuleBook` | `GenWave.TalkRules.TalkRuleBook` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkRuleReplay` | `GenWave.TalkRules.TalkRuleReplay` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkRuleSwitchboard` | `GenWave.TalkRules.TalkRuleSwitchboard` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkWordEditor` | `GenWave.TalkRules.TalkWordList` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkWordList` | `GenWave.TalkRules.TalkWordList` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkWordUsage` | `GenWave.TalkRules.TalkWordUsageCounter` | Singleton | — |
| `GenWave.TalkRules.IMemoryBreakGate` | `GenWave.TalkRules.MemoryBreakGate` | Singleton | — |
| `GenWave.TalkRules.ISelfNameRoll` | `GenWave.TalkRules.SelfNameRoll` | Singleton | — |

## GenWave.Tts (30 seams)

| Port | Adapter | Lifetime | Notes |
|---|---|---|---|
| `GenWave.Core.Abstractions.IAnnouncementCopyWriter` | `GenWave.Tts.LlmCopyWriter` | Singleton | — |
| `GenWave.Core.Abstractions.ICopyBoundsProvider` | `GenWave.Tts.OptionsMonitorCopyBoundsProvider` | Singleton | — |
| `GenWave.Core.Abstractions.ILifeClaimLlm` | `GenWave.Tts.LifeClaimLlm` | Singleton | — |
| `GenWave.Core.Abstractions.ILlmModelLister` | `GenWave.Tts.OpenAiModelLister` | Singleton | — |
| `GenWave.Core.Abstractions.IPersonaPreviewWriter` | `GenWave.Tts.LlmCopyWriter` | Singleton | — |
| `GenWave.Core.Abstractions.IRenderBudgetProvider` | `GenWave.Tts.ActiveEngineRenderBudgetProvider` | Singleton | — |
| `GenWave.Core.Abstractions.ISegmentCopyWriter` | `GenWave.Tts.DegradationGatedCopyWriter` | Singleton | wraps: `GenWave.Tts.LlmCopyWriter` (GenWave.Tts), `GenWave.Tts.TemplateCopyWriter` (GenWave.Tts) |
| `GenWave.Core.Abstractions.ISpeakerSnapshotSource` | `GenWave.Tts.SpeakerSnapshotSource` | Singleton | — |
| `GenWave.Core.Abstractions.ITtsSegmentSource` | `GenWave.Tts.TtsSegmentSource` | Singleton | — |
| `GenWave.Core.Abstractions.ITtsSynthesizer` | `GenWave.Tts.NormalizingTtsSynthesizer` | Singleton | — |
| `GenWave.Core.Abstractions.ITtsVoiceLister` | `GenWave.Tts.CachedVoiceLister` | Singleton | — |
| `GenWave.Core.Abstractions.IVerbatimSegmentRenderer` | `GenWave.Tts.TtsSegmentSource` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkSnapshotSource<GenWave.Tts.ChatSnapshotInput>` | `GenWave.Tts.ChatSnapshotSource` | Singleton | — |
| `GenWave.Core.TalkRules.ITalkSnapshotSource<GenWave.Tts.DjLineSnapshotInput>` | `GenWave.Tts.DjLineSnapshotSource` | Singleton | — |
| `GenWave.Tts.IActiveVoiceEngine` | `GenWave.Tts.RoutedActiveVoiceEngine` | Singleton | wraps: `GenWave.Tts.ActiveVoiceEngine` (GenWave.Tts) |
| `GenWave.Tts.IBreakCallbacks` | `GenWave.Tts.BreakCallbacks` | Singleton | — |
| `GenWave.Tts.ICastSegmentAuthor` | `GenWave.Tts.CastSegmentAuthor` | Singleton | — |
| `GenWave.Tts.IDegradationModeReader` | `GenWave.Tts.DegradationController` | Singleton | — |
| `GenWave.Tts.IDependencyHealth` | `GenWave.Tts.DependencyHealthStore` | Singleton | — |
| `GenWave.Tts.IDependencyProbe` | `GenWave.Tts.PiperHealthProbe` | Singleton | also registered: `GenWave.Tts.OllamaHealthProbe` (GenWave.Tts), `GenWave.Tts.LlmContextWindowProbe` (GenWave.Tts), `GenWave.Tts.KokoroHealthProbe` (GenWave.Tts) |
| `GenWave.Tts.IFallbackProfileRenderer` | `GenWave.Tts.KokoroFallbackRenderer` | Singleton | also registered: `GenWave.Tts.PiperTtsSynthesizer` (GenWave.Tts) |
| `GenWave.Tts.ILlmContextWindow` | `GenWave.Tts.LlmContextWindow` | Singleton | — |
| `GenWave.Tts.INamedEngineSynthesizer` | `GenWave.Tts.NamedEngineSynthesizer` | Singleton | — |
| `GenWave.Tts.ISafeSegmentAuthor` | `GenWave.Tts.SafeSegmentAuthor` | Singleton | — |
| `GenWave.Tts.ISoundTagCapProvider` | `GenWave.Tts.OptionsMonitorSoundTagCapProvider` | Singleton | — |
| `GenWave.Tts.ISoundTagOfferProvider` | `GenWave.Tts.ActiveEngineSoundTagOfferProvider` | Singleton | — |
| `GenWave.Tts.ISpeechNormalizationPreview` | `GenWave.Tts.NormalizingTtsSynthesizer` | Singleton | — |
| `GenWave.Tts.IVoiceEngineRegistry` | `GenWave.Tts.VoiceEngineRegistry` | Singleton | — |
| `GenWave.Tts.IVoiceListingCache` | `GenWave.Tts.CachedVoiceLister` | Singleton | — |
| `GenWave.Tts.IVoiceResolver` | `GenWave.Tts.ActiveEngineVoiceResolver` | Singleton | — |
