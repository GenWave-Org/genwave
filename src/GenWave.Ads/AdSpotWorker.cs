namespace GenWave.Ads;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.Logging;
using GenWave.Core.Playout;
using GenWave.Tts;

/// <summary>
/// The off-air-clock ad pipeline's own tick loop (SPEC F159.3, F159.4, F161.1; STORY-389, STORY-391;
/// PLAN T402) — the <c>CrosstalkStockWorker</c> posture applied to ads: a periodic tick, a try/catch so
/// one bad tick never kills the loop, and every actual DECISION delegated to a framework-free
/// collaborator (<see cref="AdScriptValidator"/>, <see cref="AdRenderService"/>) or a store. This class
/// only sequences four passes per tick — repair, retire, refill, render — and owns the two pieces of
/// state that are genuinely I/O-shell concerns: the render-budget/break-window cancellation plumbing
/// below.
///
/// <para>
/// <b>Four passes, one fixed order (PLAN T402's own design).</b> Every tick runs, in this order:
/// </para>
/// <list type="number">
/// <item><b>Repair</b> (PLAN T402 review block 4, RE-RULED at review F1/F4, WINDOW-CORRECTED at
/// review F6) — see <see cref="RepairReadyEligibilityAsync"/>'s own remarks for the guarded shape: a
/// Ready spot's media row is re-flipped <c>eligible=true</c> ONLY when it is currently ineligible AND
/// the spot's own ready transition is recent (inside <see cref="AdSpotRepairWindow"/>'s own window —
/// deliberately WIDER than the guardian's own grace alone, see that class's own remarks for why a
/// narrower window is mathematically unreachable at production defaults) — never an unconditional,
/// every-tick write. Running this FIRST, every tick, still means <see cref="RefillIfNeededAsync"/>'s
/// own <see cref="IAdSpotStore.CountStockGeneratedAsync"/> read never needs to change its own SQL to
/// stay honest — by the time it runs, every FRESH <see cref="AdState.Ready"/> row this pass could
/// still repair has already been. The repair MAKES the "does the stock count overcount" question
/// moot for a fresh row, rather than answering it a second, more complicated way; an OLD ineligible
/// ready row
/// (past the window) is left alone outright — see <see cref="RepairReadyEligibilityAsync"/>'s own
/// remarks for why that is operator intent, not a bug.</item>
/// <item><b>Retire</b> (SPEC F159.3) — every <see cref="AdState.Ready"/> llm/pack spot older than
/// <c>Station:Ads:RefreshDays</c> retires, its media row flipped <c>eligible=false</c> via
/// <see cref="IAuthoredCatalogWriter.SetEligibleAsync"/> (F159.3's own explicit choice, PLAN T402
/// review block 3) — never deleted (F159.1). <see cref="AdSource.Owner"/> spots never appear here at
/// all: <see cref="IAdSpotStore.ListReadyOlderThanAsync"/> excludes them at the store (SPEC F159.3's
/// exemption, STORY-389 AC5).</item>
/// <item><b>Refill</b> (SPEC F159.3, as-built rider gh-#689) — when the POST-repair, POST-retire
/// STOCK count (llm/pack spots in draft, approved, rendering, or ready — every generated spot that is
/// stock or on its way to it; never the ready shelf alone, which under <c>AutoApprove=false</c> stays
/// at zero while drafts pile up one per tick, forever) sits below
/// <c>Station:Ads:TargetCount</c>, samples one enabled brief and generates ONE new spot (never a
/// catch-up loop within a single tick — the SAME "opportunistic, paced by the tick cadence, never a
/// burst" posture <c>CrosstalkStockWorker</c> already keeps for banter). Lands <c>draft</c> or
/// <c>approved</c> per the live <c>Station:Ads:AutoApprove</c> read (SPEC F159.4, STORY-389 AC2/AC3) —
/// running BEFORE the render pass below means an auto-approved spot can render in the SAME tick it was
/// generated.</item>
/// <item><b>Render</b> (SPEC F161.1, STORY-391 AC4/AC6; STORY-432, PLAN T456, gh-#745) — drains every
/// <see cref="AdState.Approved"/> spot this tick, up to <see cref="MaxRendersPerTick"/>, re-checking
/// <see cref="IOnAirRenderSignal.InFlight"/> before every claim and wrapping each render in a
/// worker-owned render-budget <see cref="CancellationTokenSource"/>. See
/// <see cref="RenderDueAsync"/>'s own remarks for the full drain/cancel-in-flight/budget shape.</item>
/// </list>
///
/// <para>
/// <b>The break-window gate covers RENDER only, never generation (T402's own scoping decision).</b>
/// SPEC F161.1's own text frames the gate around "spot renders never compete with a boundary's patter
/// budget" — STORY-391 AC4's own three facts are all about the render half too. Script generation (one
/// LLM completion, no TTS/ffmpeg) is comparatively cheap and, unlike a render, never wedges an audio
/// pipeline the on-air boundary itself depends on — gating it too would be a broader claim than either
/// the SPEC text or the pending specs actually make. A later task can widen this if the ear or the
/// metrics ever say otherwise.
/// </para>
/// </summary>
public sealed class AdSpotWorker(
    IAdSpotStore spotStore,
    IAdBriefStore briefStore,
    ISponsorStore sponsorStore,
    AdScriptWriter scriptWriter,
    AdRenderService renderService,
    IPatterDurationEstimator durationEstimator,
    IAudiencePostureProvider audiencePosture,
    IAuthoredCatalogWriter catalogWriter,
    IAdminMediaLookup adminLookup,
    AdSpotStamper stamper,
    AdSpeakerVoices speakerVoices,
    IOnAirRenderSignal onAirRenderSignal,
    IBoothLogAppender boothLog,
    IAppVersion appVersion,
    IOptionsMonitor<AdsOptions> adsOptions,
    IOptionsMonitor<LlmOptions> llmOptions,
    IConfiguration configuration,
    IActiveVoiceEngine activeEngine,
    TimeProvider timeProvider,
    ILogger<AdSpotWorker> logger) : BackgroundService
{
    /// <summary>
    /// Every generated spot targets this length (T402's own build-time choice — no signal upstream of
    /// this worker picks 15/30/60 yet; T403's owner editor is where a human eventually sets a
    /// different one). Matches <c>station.ad_spot.spot_seconds</c>'s own DB default (db/42) — the
    /// safest "no stronger signal exists yet" middle ground of the three shipped structures.
    /// </summary>
    const int GeneratedSpotSeconds = 30;

    /// <summary>
    /// The render drain's own per-tick ceiling (STORY-432, PLAN T456, gh-#745) — a constant, not a
    /// knob: one tick draining the ENTIRE approved queue with no cap could, on a large backlog, run
    /// long enough to starve the next tick's repair/retire/refill passes and never yield the render
    /// budget the on-air chain needs. 25 is generous headroom above any queue this station's own
    /// <c>Station:Ads:TargetCount</c> stock target is ever expected to build
    /// (<see cref="AdStockSettingsReader.DefaultTargetCount"/> is 12) while still bounding a single
    /// tick's worst case.
    /// </summary>
    internal const int MaxRendersPerTick = 25;

    /// <summary>How often an in-flight render re-checks <see cref="onAirRenderSignal"/> — the SAME
    /// order of magnitude as <c>CrosstalkStockWorker.WatchdogInterval</c>, for the identical reason: the
    /// fastest this state can actually change, so a break window opening mid-render is caught within a
    /// few seconds, never left to run the render's own full budget.</summary>
    static readonly TimeSpan RenderWatchdogInterval = TimeSpan.FromSeconds(3);

    /// <summary>gh-#854 — spots whose stale re-render already failed once this process lifetime; never
    /// retried until the next boot clears this set (a hot-loop guard, not a permanent skip).</summary>
    readonly HashSet<long> staleReRenderSkip = [];

    /// <summary>gh-#854 — true once the "backlog is empty" INFO line has fired, so a quiet backlog
    /// doesn't log the same line again every tick.</summary>
    bool staleBacklogAnnouncedEmpty;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tickInterval = TimeSpan.FromMinutes(adsOptions.CurrentValue.WorkerIntervalMinutes);
        logger.LogInformation("Ad spot worker started: every {IntervalMinutes}m", tickInterval.TotalMinutes);

        try
        {
            using var timer = new PeriodicTimer(tickInterval, timeProvider);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await TickOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // expected: host shutdown
        }

        logger.LogInformation("Ad spot worker stopped");
    }

    /// <summary>One tick, internal so a spec can drive it directly without the real timer (mirrors
    /// <c>CrosstalkStockWorker.TickOnceAsync</c>'s own precedent). Never throws past the "caller
    /// cancelled" case — every other fault is logged and swallowed, so one bad tick never stops the
    /// loop.</summary>
    internal async Task TickOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            var settings = AdStockSettingsReader.Read(configuration);
            var liveSettings = AdLiveSettingsReader.Read(configuration, activeEngine);

            // gh-#854 — drains db/48's own pending_retire_media_id/pending_confirm_media_id columns
            // before anything else: cheap (usually empty), and together they are what makes a swap's own
            // post-commit eligibility flips durable across a crash or a failed flip rather than an
            // accepted, silent race.
            await DrainPendingRetiresAsync(stoppingToken);
            await DrainPendingConfirmsAsync(stoppingToken);
            await RepairReadyEligibilityAsync(stoppingToken);
            await RetireStaleAsync(settings.RefreshDays, stoppingToken);
            await RefillIfNeededAsync(settings, liveSettings, stoppingToken);
            var approvedQueueEmpty = await RenderDueAsync(liveSettings, stoppingToken);

            // gh-#854 — the background re-render pass only ever gets the leftover budget: new/approved
            // work always comes first, and this only runs when RenderDueAsync found genuinely nothing
            // approved left (never merely because the on-air gate or a cancelled render broke it early).
            if (approvedQueueEmpty)
                await ReRenderOneStaleAsync(liveSettings, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ad spot worker tick failed; continuing on the next tick");
        }
    }

    /// <summary>
    /// gh-#854's own durable-retry drain: every row <see cref="IAdSpotStore.ListPendingRetiresAsync"/>
    /// returns already had its swap committed — the ONLY thing left to do for each is turn the old
    /// media row ineligible and clear the marker, exactly what
    /// <c>GenWave.MediaLibrary.Station.AdSpotRepository.SwapRenderedMediaAsync</c>'s own post-commit
    /// half already attempted once and either never finished (a crash) or failed outright. Calls
    /// <see cref="IAdSpotStore.ClearReferencedPendingRetiresAsync"/> FIRST, every tick — an operator who
    /// re-pointed a spot at the pending old media clears it there, before this loop's own read, rather
    /// than this loop ever re-flipping a row an operator meant to keep on. Bounded by that store call's
    /// own ceiling (no separate cap kept here, the SAME posture
    /// <see cref="RepairReadyEligibilityAsync"/>'s own remarks already take against
    /// <c>ListByStateAsync</c>'s clamp) — a large backlog drains a bit more each tick rather than
    /// blocking this one. gh-#854: <see cref="IAuthoredCatalogWriter.SetEligibleAsync"/> returning
    /// <see langword="false"/> means the row was already purged — a row that no longer exists can't air
    /// regardless, so that clears the marker exactly like a successful flip; only a THROWN flip stays
    /// pending, retried the next tick, until it lands or an operator re-points the spot at the old media
    /// itself (in which case the store's own guard clears the marker without ever calling here again).
    /// </summary>
    async Task DrainPendingRetiresAsync(CancellationToken ct)
    {
        await spotStore.ClearReferencedPendingRetiresAsync(ct);

        var pending = await spotStore.ListPendingRetiresAsync(ct);
        foreach (var retire in pending)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                if (!await catalogWriter.SetEligibleAsync(retire.OldMediaId, eligible: false, ct))
                {
                    logger.LogInformation(
                        "Ad spot {Id} pending retire of media {OldMediaId} was already purged",
                        retire.SpotId, retire.OldMediaId);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex,
                    "Ad spot {Id} pending retire of media {OldMediaId} threw; leaving it pending for the next tick",
                    retire.SpotId, retire.OldMediaId);
                continue;
            }

            await spotStore.ClearPendingRetireAsync(retire.SpotId, retire.OldMediaId, ct);
        }
    }

    /// <summary>gh-#854's own durable-retry drain, the confirm half — <see cref="DrainPendingRetiresAsync"/>'s
    /// own shape, one marker over. Every row <see cref="IAdSpotStore.ListPendingConfirmsAsync"/> returns
    /// already had its swap committed; guarded by <see cref="IAdSpotStore.IsReadyOnMediaAsync"/> before
    /// ever attempting the flip (gh-#854) — an operator retiring the spot, or a later swap moving it
    /// on again, between the original swap's own commit and this tick must never revive a row the
    /// operator meant to pull. A guard that declines, or a flip that reports <see langword="false"/> (a
    /// purged new row), clears the marker exactly like a successful flip; only a thrown flip leaves
    /// it pending for the next tick.</summary>
    async Task DrainPendingConfirmsAsync(CancellationToken ct)
    {
        var pending = await spotStore.ListPendingConfirmsAsync(ct);
        foreach (var confirm in pending)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                if (!await spotStore.IsReadyOnMediaAsync(confirm.SpotId, confirm.NewMediaId, ct))
                {
                    // Guard declined: nothing left to confirm.
                }
                else if (await catalogWriter.SetEligibleAsync(confirm.NewMediaId, eligible: true, ct))
                {
                    // gh-#863 — re-read after the flip; see SwitchBackOffIfMovedOnAsync.
                    await SwitchBackOffIfMovedOnAsync(confirm.SpotId, confirm.NewMediaId, ct);
                }
                else
                {
                    logger.LogWarning(
                        "Ad spot {Id} pending confirm of media {NewMediaId} was already purged before confirming eligible",
                        confirm.SpotId, confirm.NewMediaId);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex,
                    "Ad spot {Id} pending confirm of media {NewMediaId} threw; leaving it pending for the next tick",
                    confirm.SpotId, confirm.NewMediaId);
                continue;
            }

            await spotStore.ClearPendingConfirmAsync(confirm.SpotId, confirm.NewMediaId, ct);
        }
    }

    /// <summary>
    /// PLAN T402 review block 4's own repair sweep, RE-RULED at review F1/F4, WINDOW-CORRECTED at
    /// review F6: the write is guarded on BOTH the media row's current value and the spot's own
    /// recency — never the unconditional, every-tick <c>SetEligibleAsync(true)</c> the first cut ran
    /// (which bumped the row's own xmin/ETag on every single tick, whether or not the value actually
    /// changed, and fought an operator who had deliberately disabled an aged ready ad's own media
    /// row).
    ///
    /// <para>
    /// <b>The two operator levers stay the operator's (F1c).</b> <c>never_play</c> and retire are how
    /// an operator takes a spot off the air — this sweep must never override either. A Ready spot's
    /// own media <c>eligible</c> flag is WORKER-owned for roughly one tick interval plus the
    /// guardian's own grace after the ready transition (<see cref="AdSpotRepairWindow"/> — see that
    /// class's own remarks for why the window is wider than the guardian's own grace ALONE, PLAN T402
    /// review F6: this sweep is step ONE of a tick, a spot cannot go Ready before step FOUR of that
    /// SAME tick, so the earliest this sweep can ever see a fresh one is the NEXT tick):
    /// inside that window, an ineligible row can only be the <c>MarkReadyAsync</c>-committed/
    /// <c>SetEligibleAsync(true)</c>-never-ran race (a cancellation landing exactly between the two,
    /// inside <c>CastSegmentAuthor</c>) — a genuine orphan, safe to repair. This sweep is a distinct
    /// self-heal path from gh-#854's own pending-marker drains above: it covers the confirm-committed,
    /// no-marker-stamped shape a plain <c>MarkReadyAsync</c> leaves, never a swap's own
    /// <c>pending_confirm_media_id</c> (that marker's own drain is <see cref="DrainPendingConfirmsAsync"/>
    /// above). OUTSIDE that window, an ineligible Ready row is never this sweep's doing (the worker
    /// itself always flips true within the window, and retire flips false only alongside its own
    /// <c>AdState.Retired</c> transition, which this sweep never sees again since it only reads
    /// <see cref="AdState.Ready"/>) — it can only be an operator's own hand, and this sweep leaves it
    /// alone outright, forever, no matter how far past the window.
    /// <c>GenWave.Host.Configuration.StationSettingsAllowlist</c>'s own <c>Station:Ads:*</c> remarks
    /// (GenWave.Ads must never reference that project directly, L10 — plain text, not a <c>cref</c>, on
    /// purpose) carry the SAME framing for an operator reading the settings surface.
    /// </para>
    ///
    /// <para>
    /// Bounded by <c>ListByStateAsync</c>'s own ceiling — PLAN T402 review F5b: the callee
    /// (<c>AdSpotRepository.ClampPaging</c>) clamps regardless of what this caller asks for, so no
    /// duplicate local ceiling is kept here. <c>state_changed_at desc, id desc</c> ordering (that
    /// method's own contract) is what lets this loop <c>break</c> the instant it reaches the first row
    /// outside the window — every row after it is strictly older, so none could qualify either.
    /// </para>
    /// </summary>
    async Task RepairReadyEligibilityAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var window = AdSpotRepairWindow.Compute(adsOptions.CurrentValue);

        var ready = await spotStore.ListByStateAsync(AdState.Ready, sponsorId: null, limit: int.MaxValue, offset: 0, ct: ct);
        foreach (var spot in ready.Items)
        {
            var readySince = new DateTimeOffset(spot.StateChangedAt, TimeSpan.Zero);
            if (now - readySince > window)
                break; // strictly-descending order: every later row is older still — operator intent.

            if (spot.MediaId is not { } mediaId)
                continue;

            var found = await adminLookup.GetByIdWithLibraryAsync(mediaId, ct);
            if (found is null || found.Value.Row.Eligible)
                continue; // already eligible (the common case) or the row is gone — nothing to repair.

            if (await catalogWriter.SetEligibleAsync(mediaId, eligible: true, ct))
            {
                if (await SwitchBackOffIfMovedOnAsync(spot.Id, mediaId, ct))
                    continue;
                logger.LogInformation(
                    "Ad spot {Id} ({Sponsor}) media row {MediaId} was ready but ineligible within the repair window — repaired",
                    spot.Id, LogSanitize.Strip(spot.SponsorName), mediaId);
            }
        }
    }

    /// <summary>gh-#863 — every flip-on here reads "ready on this row" first and flips second, so an
    /// operator retire committing between the two would leave the retired row airable for good (the
    /// ad picker has no ad_spot join). Re-read once the flip is on: a retire that committed before
    /// this read is undone here; one that commits after it runs its own flip-off. Returns true when it
    /// switched the row back off.</summary>
    async Task<bool> SwitchBackOffIfMovedOnAsync(long spotId, long mediaId, CancellationToken ct)
    {
        if (await spotStore.IsReadyOnMediaAsync(spotId, mediaId, ct))
            return false;

        await catalogWriter.SetEligibleAsync(mediaId, eligible: false, ct);
        logger.LogInformation(
            "Ad spot {Id} moved off media {MediaId} while it was being switched on — switched back off",
            spotId, mediaId);
        return true;
    }

    /// <summary>SPEC F159.3's refresh half — retires every stale, non-owner ready spot
    /// <see cref="IAdSpotStore.ListReadyOlderThanAsync"/> finds (owner exemption already enforced at
    /// the store, STORY-389 AC5) and flips its media row ineligible (PLAN T402 review block 3).</summary>
    async Task RetireStaleAsync(int refreshDays, CancellationToken ct)
    {
        var stale = await spotStore.ListReadyOlderThanAsync(TimeSpan.FromDays(refreshDays), ct);
        foreach (var spot in stale)
        {
            var outcome = await spotStore.RetireAsync(spot.Id, spot.Version, ct);
            if (outcome.Result != AdSpotWriteResult.Updated)
            {
                // A concurrent operator retire/edit already moved this row — never this worker's to
                // force; the next tick re-reads whatever state actually won.
                logger.LogInformation(
                    "Ad spot {Id} refresh-retire did not apply (result={Result}); leaving it for a later tick",
                    spot.Id, outcome.Result);
                continue;
            }

            if (spot.MediaId is { } mediaId)
                await catalogWriter.SetEligibleAsync(mediaId, eligible: false, ct);
        }
    }

    /// <summary>SPEC F159.3's stock half — one generation attempt when the stock count (draft through
    /// ready, llm/pack, UNPAUSED sponsors only — gh-#689's rider and SPEC F173.4's own pause narrowing,
    /// PLAN T440, see the class remarks and <see cref="IAdSpotStore.CountStockGeneratedAsync"/>'s own
    /// remarks) sits below target, never a catch-up burst (this class's own remarks). The one
    /// Information line below (STORY-420 AC1's own literal, "Ad stock below target: generating one")
    /// fires right before the ONE attempt this pass ever makes — <see cref="briefStore"/>'s own
    /// <see cref="IAdBriefStore.SampleEnabledAsync"/> already excludes a paused sponsor's briefs (SPEC
    /// F173.2), so reaching this line at all already proves the sampled brief belongs to an unpaused
    /// sponsor.</summary>
    async Task RefillIfNeededAsync(AdStockSettings settings, AdLiveSettings liveSettings, CancellationToken ct)
    {
        var stockCount = await spotStore.CountStockGeneratedAsync(ct);
        if (stockCount >= settings.TargetCount)
            return;

        // SPEC F219.9: a configured ad voice with none on the active engine could only make spots that fail to
        // render (and Failed spots do not count toward stock), so no spot is written until the voices resolve.
        if (!speakerVoices.ConfiguredVoicesResolve(liveSettings))
            return;

        var brief = await briefStore.SampleEnabledAsync(ct);
        if (brief is null)
        {
            logger.LogInformation(
                "Ad stock below target ({StockCount}/{TargetCount}) but no enabled brief to sample from",
                stockCount, settings.TargetCount);
            return;
        }

        logger.LogInformation(
            "Ad stock below target: generating one ({StockCount}/{TargetCount})", stockCount, settings.TargetCount);
        await GenerateOneAsync(brief, settings.AutoApprove, ct);
    }

    /// <summary>
    /// One brief → one script → one stored spot (SPEC F160.1-F160.3, F159.4, F171; STORY-389 AC2/AC3;
    /// STORY-390; PLAN T432). Builds the write/validation request pair through
    /// <see cref="AdScriptRequests.Build"/> (PLAN T441 hoist, shared verbatim with
    /// <see cref="AdSpotJobService"/>'s own write job) — that helper closes over the REAL
    /// <see cref="AdScriptValidator.Validate"/>, translating its result into the minimal
    /// <see cref="AdScriptValidationOutcome"/> contract <see cref="AdScriptWriter"/> (GenWave.Tts, which
    /// must never reference this project) accepts. Resolves <paramref name="brief"/>'s sponsor NAME once
    /// here, via <see cref="ISponsorStore.GetAsync"/> — <see cref="AdBrief"/> carries only
    /// <see cref="AdBrief.SponsorId"/>, never a name snapshot of its own (PLAN T432: only
    /// <see cref="AdSpot.SponsorName"/> is a stamped-at-render snapshot; a brief's own sponsor can be
    /// renamed freely between ticks with nothing on the brief itself to go stale). A sponsor gone by the
    /// time this tick runs (deleted between <see cref="IAdBriefStore.SampleEnabledAsync"/>'s own sample
    /// and this read — <c>ON DELETE RESTRICT</c> makes this vanishingly rare, never impossible under a
    /// genuine race) skips the tick outright, the SAME "nothing to generate this tick" posture
    /// <see cref="RefillIfNeededAsync"/>'s own no-enabled-brief branch already takes.
    /// </summary>
    async Task GenerateOneAsync(AdBrief brief, bool autoApprove, CancellationToken ct)
    {
        var sponsor = await sponsorStore.GetAsync(brief.SponsorId, ct);
        if (sponsor is null)
        {
            logger.LogInformation(
                "Ad brief {Id} names sponsor {SponsorId}, which no longer exists; skipping this tick",
                brief.Id, brief.SponsorId);
            return;
        }

        // Hoisted (PLAN T441): AdScriptRequests.Build is the SAME request-pair adapter
        // AdSpotJobService's own write job calls — sponsor.PackSlug (never brief.PackSlug) is what
        // decides IsPackOwned, a DIFFERENT question from "is this a pack spot" (read separately below
        // for the source-stamping line): an owner brief can still point at a pack-owned sponsor and
        // must get the pack posture regardless.
        var (writeRequest, validate) = AdScriptRequests.Build(
            sponsor, brief.Premise, brief.Tone, GeneratedSpotSeconds, audiencePosture.Current,
            llmOptions.CurrentValue.MaxCopyChars, adsOptions.CurrentValue.DurationToleranceRatio, durationEstimator,
            structure: brief.Structure);

        var result = await scriptWriter.WriteAsync(writeRequest, validate, ct);

        // SPEC F159.1: a pack-installed brief's own spot is source=pack (T402's own reading of
        // "decide + document" — the ONLY signal this worker has for which of the two applies is
        // whether the sampled brief itself carries a pack_slug); every other generated spot is
        // source=llm. Never source=owner — that source is reachable only through T403's own future
        // manual editor, never this worker.
        var source = brief.PackSlug is not null ? AdSource.Pack : AdSource.Llm;

        switch (result)
        {
            case AdScriptWriteResult.Success success:
                await spotStore.CreateAsync(
                    new NewAdSpot(
                        brief.SponsorId, BuildTitle(sponsor.Name), ComposeBriefSummary(brief), success.Script,
                        source, brief.PackSlug, GeneratedSpotSeconds, VoicePlan: null, BedMediaId: null,
                        InitialState: autoApprove ? AdState.Approved : AdState.Draft, FailReason: null),
                    ct);
                break;

            case AdScriptWriteResult.Failed { RuleId: not null } failed:
                // STORY-390 AC3: a script that never passed the validator is still recorded — visible, never silent (SPEC F159.1).
                // Script stays null: AdScriptWriteResult.Failed never carries the raw rejected text.
                await CreateFailedSpotAsync(brief, sponsor, source, failed.Reason, ct);
                break;

            case AdScriptWriteResult.StillFlagged flagged:
                // Rules mode (F220.14): an ad still flagged after its one re-ask is recorded the same way; the reason names the rules.
                await CreateFailedSpotAsync(brief, sponsor, source, flagged.Reason, ct);
                break;

            case AdScriptWriteResult.Failed failed:
                // A transport/generation fault (no RuleId) — SPEC F160.1's own skip-only floor:
                // nothing recorded, the deficit simply waits for a later tick (mirrors
                // CrosstalkScriptWriter's own discard; never a system Failed row for e.g. an extended
                // LLM outage flooding the table one row per tick).
                //
                // LogSanitize.Strip on BOTH interpolated values (PLAN T402 review F3, the CodeQL
                // cs/log-forging family, the AdRenderService.TryMarkFailedAsync precedent one file
                // over): sponsor.Name is operator/pack-authored text and failed.Reason is a THIRD-PARTY
                // transport/generation detail (an exception message, a completion fragment) — neither
                // is bounded upstream the way a validator violation's own EchoForReason already is.
                logger.LogInformation(
                    "Ad script generation skipped for sponsor {Sponsor}: {Reason}",
                    LogSanitize.Strip(sponsor.Name), LogSanitize.Strip(failed.Reason));
                break;
        }
    }

    Task CreateFailedSpotAsync(AdBrief brief, Sponsor sponsor, AdSource source, string reason, CancellationToken ct) =>
        spotStore.CreateAsync(
            new NewAdSpot(
                brief.SponsorId, BuildTitle(sponsor.Name), ComposeBriefSummary(brief), Script: null,
                source, brief.PackSlug, GeneratedSpotSeconds, VoicePlan: null, BedMediaId: null,
                AdState.Failed, reason),
            ct);

    static string BuildTitle(string sponsorName) => $"{sponsorName} spot";

    static string? ComposeBriefSummary(AdBrief brief) => (brief.Premise, brief.Tone) switch
    {
        (null, null) => null,
        ({ } premise, null) => premise,
        (null, { } tone) => tone,
        ({ } premise, { } tone) => $"{premise} ({tone})",
    };

    /// <summary>
    /// SPEC F161.1, STORY-391 AC4/AC6; STORY-432, PLAN T456 (gh-#745): drains every
    /// <see cref="AdState.Approved"/> spot this tick, one claim at a time, until the queue is empty, a
    /// claim conflicts, a render is cancelled by the budget or an on-air break window, or
    /// <see cref="MaxRendersPerTick"/> renders have landed — whichever comes first.
    /// <c>tests/GenWave.Ads.Tests/Specs/Story391_AdSpotWorker.cs</c>'s own retired
    /// <c>ScenarioOneSpotPerTick</c> fact ("two approved spots take two ticks") is exactly what this
    /// drain replaces: an approved queue no longer waits one tick per spot.
    ///
    /// <para>
    /// <b>The gate is re-checked before every claim, not once per tick (STORY-432 AC4).</b>
    /// <see cref="onAirRenderSignal"/> can flip to in-flight WHILE this loop is draining a longer
    /// queue; the loop breaks the instant it does, before the next claim — never merely skipping the
    /// render call for a spot already claimed.
    /// </para>
    ///
    /// <para>
    /// <b>A per-spot render failure never stops the drain (STORY-432 AC3).</b>
    /// <see cref="AdRenderService.RenderAsync"/> already marks a failed spot's own row
    /// <see cref="AdState.Failed"/> before returning <see cref="AdRenderOutcome.Failed"/> — this loop
    /// simply claims the next approved spot and keeps going; there is nothing more for this worker to
    /// do to the failed row. A <see cref="AdRenderOutcome.ClaimConflict"/>, or a genuine render
    /// cancellation from the budget/break-window (both resolved inside <see cref="RenderClaimedAsync"/>
    /// before it returns <see langword="null"/>), DOES stop the drain for this tick: a claim conflict
    /// means the guardian is racing this worker over the SAME row (see
    /// <see cref="AdRenderOutcome.ClaimConflict"/>'s own remarks — the row is already back to approved,
    /// the next tick retries it), and a cancelled render means the on-air chain now needs the CPU this
    /// tick was about to spend rendering.
    /// </para>
    /// </summary>
    /// <returns><see langword="true"/> only when the approved queue was genuinely empty (gh-#854) — never
    /// on an early break for the on-air gate, a cancelled render, a claim conflict, or
    /// <see cref="MaxRendersPerTick"/>.</returns>
    async Task<bool> RenderDueAsync(AdLiveSettings liveSettings, CancellationToken stoppingToken)
    {
        var rendered = 0;
        var queueEmpty = false;
        for (var i = 0; i < MaxRendersPerTick; i++)
        {
            if (onAirRenderSignal.InFlight)
                break;

            if (await spotStore.ClaimNextApprovedAsync(stoppingToken) is not { } claimed)
            {
                queueEmpty = true;
                break;
            }

            var outcome = await RenderClaimedAsync(claimed, liveSettings, stoppingToken);
            if (outcome is null or AdRenderOutcome.ClaimConflict)
                break; // cancelled render (budget/break-window) or a claim conflict: stop this tick.

            if (outcome is AdRenderOutcome.Rendered)
                rendered++;
            // AdRenderOutcome.Failed: the spot is already marked failed — keep draining (STORY-432 AC3).
        }

        if (rendered > 0)
            logger.LogInformation("Ad spot worker rendered {Count} approved spot(s) this tick", rendered);

        return queueEmpty;
    }

    /// <summary>gh-#865 — one booth-log line per landed swap, so a changed take always has a visible
    /// reason. Best-effort: the swap already committed, so a booth-log failure is only a dropped line,
    /// never a failed tick.</summary>
    async Task NarrateAutoRerenderAsync(AdSpot spot, CancellationToken ct)
    {
        var summary = $"Ad \"{LogSanitize.Strip(spot.Title)}\" for {LogSanitize.Strip(spot.SponsorName)} " +
                      $"was re-rendered automatically on {appVersion.Display}. The new take replaces the old one.";
        try
        {
            await boothLog.AppendAsync(new BoothLogAppendRequest(AutoRerenderBoothKind, summary, PersonaId: null), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Booth log write failed for ad spot {Id}'s re-render line; entry dropped", spot.Id);
        }
    }

    /// <summary>The booth-log kind <see cref="NarrateAutoRerenderAsync"/> writes (gh-#865).</summary>
    internal const string AutoRerenderBoothKind = "ad-rerendered";

    /// <summary>gh-#854 — the background re-render pass: at most ONE stale <see cref="AdState.Ready"/>
    /// spot per tick, only once <see cref="RenderDueAsync"/> reports the approved queue is genuinely
    /// empty. The spot never leaves <see cref="AdState.Ready"/> for this — the old media keeps airing
    /// unless and until <see cref="IAdSpotStore.SwapRenderedMediaAsync"/> commits the swap itself,
    /// atomically, inside <see cref="AdRenderService.RenderStaleAsync"/>; there is nothing left for
    /// this method to reconcile once that call returns.</summary>
    async Task ReRenderOneStaleAsync(AdLiveSettings liveSettings, CancellationToken stoppingToken)
    {
        if (onAirRenderSignal.InFlight)
            return;

        if (await spotStore.FindStaleReadyAsync(AdRenderMarker.For(liveSettings), staleReRenderSkip, stoppingToken) is not { } spot)
        {
            if (!staleBacklogAnnouncedEmpty)
            {
                logger.LogInformation("Ad spot worker's stale re-render backlog is empty");
                staleBacklogAnnouncedEmpty = true;
            }
            return;
        }

        staleBacklogAnnouncedEmpty = false;

        if (spot.MediaId is not { } oldMediaId)
        {
            // Unreachable in practice — db/43's own CHECK enforces Ready implies media_id IS NOT NULL —
            // but never `!`: skip defensively rather than crash the tick.
            logger.LogWarning("Ad spot {Id} is Ready with no media id; skipping its stale re-render", spot.Id);
            staleReRenderSkip.Add(spot.Id);
            return;
        }

        // Cheap, non-authoritative upfront skip (gh-#854) — avoids a wasted render every boot for a
        // spot whose old media is already gone, ineligible, or never_play.
        // IAdSpotStore.SwapRenderedMediaAsync re-checks the SAME facts fresh, atomically, immediately
        // before the swap itself; only a check made at that exact moment is honest against an operator
        // disabling the row mid-render, so this upfront check is never the guard, purely a wasted-render
        // avoidance.
        if (!AdminMediaAirability.CanStillAir((await adminLookup.GetByIdWithLibraryAsync(oldMediaId, stoppingToken))?.Row))
        {
            logger.LogWarning(
                "Ad spot {Id} media {MediaId} no longer resolves, or is ineligible/never_play; skipping its stale re-render",
                spot.Id, oldMediaId);
            staleReRenderSkip.Add(spot.Id);
            return;
        }

        using var budgetCts = new CancellationTokenSource(
            TimeSpan.FromSeconds(adsOptions.CurrentValue.RenderBudgetSeconds), timeProvider);
        using var renderCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, budgetCts.Token);
        using var watchdogCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

        var breakWindowOpened = false;
        var watchdog = WatchOnAirRenderAsync(renderCts, () => breakWindowOpened = true, watchdogCts.Token);

        try
        {
            var outcome = await renderService.RenderStaleAsync(
                spot, oldMediaId, liveSettings, appVersion.Display, renderCts.Token);
            if (outcome is AdStaleRenderOutcome.Swapped)
            {
                logger.LogInformation(
                    "Ad spot {Id} stale re-render swapped off media {OldMediaId} (render_version {Version})",
                    spot.Id, oldMediaId, AdRenderMarker.For(liveSettings));
                await NarrateAutoRerenderAsync(spot, stoppingToken);
            }
            else
                // AdRenderService.FailStaleAsync already logged the reason — nothing to add.
                staleReRenderSkip.Add(spot.Id);
        }
        catch (OperationCanceledException) when (renderCts.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            if (breakWindowOpened)
                // A break-window yield stays retryable — the very next tick, no skip. Unlike
                // RecoverFromCanceledRenderAsync's own approved-queue path, there is nothing to re-arm:
                // this spot never left Ready.
                logger.LogInformation("Ad spot {Id} stale re-render yielded to an on-air break window; retrying next tick", spot.Id);
            else
            {
                // A genuine budget timeout joins the process-lifetime skip set (gh-#854): a single
                // always-slow spot must never starve every stale spot behind it.
                logger.LogWarning(
                    "Ad spot {Id} stale re-render exceeded its {BudgetSeconds}s budget; skipping it for the rest of this process",
                    spot.Id, adsOptions.CurrentValue.RenderBudgetSeconds);
                staleReRenderSkip.Add(spot.Id);
            }
        }
        finally
        {
            await watchdogCts.CancelAsync();
            await watchdog;
        }
    }

    /// <summary>
    /// Renders exactly one already-claimed spot — <see cref="RenderDueAsync"/>'s own per-claim body,
    /// extracted at PLAN T456 so the drain loop above can tell a genuine <see cref="AdRenderOutcome"/>
    /// apart from a cancelled render (<see langword="null"/>) without duplicating the
    /// <see cref="CancellationTokenSource"/> plumbing per claim. Once started, a worker-owned linked
    /// <see cref="CancellationTokenSource"/> carries TWO independent cancellation sources into
    /// <see cref="AdRenderService.RenderAsync"/>:
    /// <list type="bullet">
    /// <item>a hard <see cref="AdsOptions.RenderBudgetSeconds"/> timeout (PLAN T402 review block 2 — a
    /// wedged Kokoro/ffmpeg must not hang this tick forever; sized generously above any real spot's
    /// render time — see that option's own remarks), and</item>
    /// <item>the SAME watchdog poll <c>CrosstalkStockWorker</c> already uses one project over
    /// (<see cref="WatchOnAirRenderAsync"/>) — cancels the instant a real on-air render starts mid-flight
    /// (STORY-391 AC4's own second fact).</item>
    /// </list>
    /// A cancellation from EITHER source reaches <see cref="AdRenderService.RenderAsync"/> identically
    /// (it never distinguishes them, by design — see that class's own remarks); THIS method is the one
    /// place that tells them apart, because only it knows which watcher actually fired
    /// (<paramref name="breakWindowOpened"/> in <see cref="RecoverFromCanceledRenderAsync"/>'s own
    /// signature) — a genuine budget timeout marks the spot <see cref="AdState.Failed"/> (an operator
    /// retry is the right next step for a systematically wedged backend), while a break-window yield
    /// re-arms it straight back to <see cref="AdState.Approved"/> via <see cref="IAdSpotStore.ReArmAsync"/>
    /// so the very next tick — no operator required — resumes it (STORY-391 AC4's own third fact). Either
    /// way this method returns <see langword="null"/>, telling <see cref="RenderDueAsync"/> to stop the
    /// drain for this tick rather than claim another spot.
    ///
    /// <para>
    /// <b>Cast pick happens here (SPEC F167; STORY-402; PLAN T415)</b> — between the claim
    /// and the render call, on the just-claimed row, via
    /// <see cref="AdSpotStamper.StampCastIfNeededAsync"/> (hoisted PLAN T442 ruling, the preview job's
    /// own render pass calls the SAME helper). Every path that reaches <see cref="AdState.Approved"/>
    /// (owner draft, pack spot, LLM spot) is claimed by the SAME call above and so takes the SAME
    /// single cast-pick step — there is no separate branch for "who wrote this spot".
    /// </para>
    ///
    /// <para>
    /// <b>Bed pick happens here too (SPEC F168; STORY-403; PLAN T416)</b> — right after the cast stamp,
    /// via <see cref="AdSpotStamper.StampBedIfNeededAsync"/>, the SAME "stamp the just-claimed row, once,
    /// before the render call" shape as the cast pick immediately above: no separate branch for "who
    /// wrote this spot", and an owner's own explicit <see cref="AdSpot.BedMediaId"/> is never
    /// second-guessed (SPEC F168.5).
    /// </para>
    /// </summary>
    async Task<AdRenderOutcome?> RenderClaimedAsync(AdSpot claimed, AdLiveSettings liveSettings, CancellationToken stoppingToken)
    {
        var castStamped = await stamper.StampCastIfNeededAsync(claimed, liveSettings, stoppingToken);
        var spot = await stamper.StampBedIfNeededAsync(castStamped, stoppingToken);

        using var budgetCts = new CancellationTokenSource(
            TimeSpan.FromSeconds(adsOptions.CurrentValue.RenderBudgetSeconds), timeProvider);
        using var renderCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, budgetCts.Token);
        using var watchdogCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

        var breakWindowOpened = false;
        var watchdog = WatchOnAirRenderAsync(renderCts, () => breakWindowOpened = true, watchdogCts.Token);

        try
        {
            var outcome = await renderService.RenderAsync(spot, liveSettings, renderCts.Token);
            LogOutcome(spot.Id, outcome);
            return outcome;
        }
        catch (OperationCanceledException) when (renderCts.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            await RecoverFromCanceledRenderAsync(spot.Id, breakWindowOpened);
            return null;
        }
        finally
        {
            await watchdogCts.CancelAsync();
            await watchdog;
        }
    }

    void LogOutcome(long spotId, AdRenderOutcome outcome)
    {
        switch (outcome)
        {
            case AdRenderOutcome.Rendered:
                logger.LogInformation("Ad spot {Id} rendered and is ready to air", spotId);
                break;
            case AdRenderOutcome.Failed:
                // AdRenderService.TryMarkFailedAsync already logged the reason — nothing to add.
                break;
            case AdRenderOutcome.ClaimConflict:
                logger.LogWarning(
                    "Ad spot {Id} claim conflict — the guardian likely re-armed it mid-render; stopping this tick without retry",
                    spotId);
                break;
        }
    }

    /// <summary>
    /// Best-effort recovery after <see cref="RenderClaimedAsync"/>'s own <c>renderCts</c> fired
    /// (PLAN T402) — uses <see cref="CancellationToken.None"/> deliberately: the
    /// token that carried this render is already dead, and this bookkeeping write must still land even
    /// if <paramref name="spotId"/>'s own render was cancelled by the very budget/host-shutdown signal
    /// that would otherwise cancel this cleanup too.
    /// </summary>
    async Task RecoverFromCanceledRenderAsync(long spotId, bool breakWindowOpened)
    {
        if (breakWindowOpened)
        {
            logger.LogInformation(
                "Ad spot {Id} render yielded to an on-air break window; re-arming for a later tick", spotId);
            if (!await spotStore.ReArmAsync(spotId, CancellationToken.None))
            {
                logger.LogInformation(
                    "Ad spot {Id} ReArmAsync found it no longer Rendering — already resolved elsewhere", spotId);
            }
            return;
        }

        logger.LogWarning(
            "Ad spot {Id} render exceeded its {BudgetSeconds}s budget; marking failed",
            spotId, adsOptions.CurrentValue.RenderBudgetSeconds);
        if (!await spotStore.MarkFailedAsync(spotId, "render: exceeded the worker's own render budget", CancellationToken.None))
        {
            logger.LogInformation(
                "Ad spot {Id} MarkFailedAsync (budget) found it no longer Rendering — already resolved elsewhere",
                spotId);
        }
    }

    /// <summary>Cancels <paramref name="workCts"/> the instant an on-air render is in flight, calling
    /// <paramref name="onBreakWindowOpened"/> first so the caller can tell a yield from the budget timeout.</summary>
    Task WatchOnAirRenderAsync(CancellationTokenSource workCts, Action onBreakWindowOpened, CancellationToken ct) =>
        RenderWatchdog.WatchAsync(
            RenderWatchdogInterval, timeProvider, () => onAirRenderSignal.InFlight, workCts, onBreakWindowOpened, ct);
}
