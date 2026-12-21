using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Ads;
using GenWave.Core.Logging;
using GenWave.Tts;

namespace GenWave.Host.Api;

/// <summary>
/// The Briefs admin surface (SPEC F162.1 — the Briefs tab: list pack + owner briefs with
/// enable/disable toggles and an add form; SPEC F171.6 — briefs belong to a sponsor, no free-text
/// company name; STORY-392, STORY-411; PLAN T403b, T435) — <c>GET/POST /api/ad-briefs</c>,
/// <c>PATCH /api/ad-briefs/{id}</c>. <see cref="AdminSurfaceAttribute"/> +
/// <see cref="AuthorizationPolicies.Curation"/>, the exact <see cref="AdsController"/> precedent one
/// admin surface over (SPEC F171.6's own briefs live in the SAME "shaping the library" plane an ad
/// spot does).
///
/// <para>
/// <b>The sponsor-first contract (SPEC F171.6, STORY-411).</b> <c>POST</c> takes <c>sponsorId</c>, not
/// a free-text company name: a missing/null <c>sponsorId</c> is 400 <c>sponsor_required</c>, an unknown
/// one is 404 <c>sponsor_not_found</c> — resolved via <see cref="ISponsorStore.GetAsync"/> BEFORE the
/// insert, so an unknown id never surfaces as a raw <c>23503</c> foreign-key violation turned 500 (see
/// <see cref="Create"/>'s own remarks). Every response row carries a <see cref="SponsorRefDto"/> under
/// <c>sponsor</c> — <c>id</c>/<c>name</c>/<c>paused</c> — and no field anywhere on this wire duplicates
/// that name as a second free-text column; a brief's advertiser IS its sponsor's own <c>name</c>.
/// Uniqueness moved from the old <c>(pack_slug, free-text name)</c> pairing to
/// <c>(sponsor_id, folded premise)</c> under T431/T432: several angles per
/// sponsor are legal (SPEC F171.6), the SAME angle for the SAME sponsor twice is 409
/// <c>duplicate_brief</c>. A PAUSED sponsor still accepts a new brief — pausing withholds a sponsor's
/// spots from air (SPEC F171.4), it does not lock its briefs from editing; PLAN T440 is where pause
/// gates the ad worker's own refill sampling, not here.
/// </para>
///
/// <para>
/// <b>Rulings this task carries (PLAN T403b, documented here since <c>IAdBriefStore</c>'s own XML
/// docs already carry the store-level half of each):</b>
/// </para>
/// <list type="bullet">
/// <item><b>GET is a bare, unpaged list (T403b's own YAGNI call).</b> <see cref="AdsController.List"/>
/// pages (dozens-to-hundreds of ad spots, growing without bound over the station's lifetime); a brief
/// is an operator-curated catalog entry — dozens, not thousands — so <see cref="List"/> returns a
/// plain <c>AdBriefDto[]</c>, the <c>LibrariesController.List</c> precedent, never a
/// <c>{ items, total }</c> envelope implying paging metadata that does not exist. If the brief
/// universe ever grows past what a single unpaged read comfortably serves, that is the day this
/// method grows a <c>limit</c>/<c>offset</c> pair — not before.</item>
/// <item><b>POST creates OWNER briefs only, and 409s on a duplicate angle rather than silently
/// updating (SPEC F171.6, PLAN T403b/T432's own ruling).</b>
/// Insert-or-update is pack-install only (<see cref="IAdBriefStore.UpsertAllAsync"/>): a
/// caller-facing POST that silently overwrote an existing owner brief for the same
/// (sponsor, premise) would violate STORY-392 AC5's own "surfaces as 409, not a silent write" demand.
/// <see cref="Create"/> calls <see cref="IAdBriefStore.CreateOwnerAsync"/> instead, whose own
/// <c>ON CONFLICT ... DO NOTHING</c> makes the cap check atomic — no exists-then-insert race. Since
/// T431/T432 moved the collision key from the old <c>(pack_slug, free-text name)</c> pairing to
/// <c>(sponsor_id, premise_key)</c>, a SECOND owner brief for the SAME sponsor with a DIFFERENT premise
/// is a legal second row (SPEC F171.6 — several angles per sponsor); the 409 fires only when the
/// premise (folded, blank treated as no premise) repeats too.</item>
/// <item><b>PATCH toggles ANY brief, pack or owner (T403b's own reading of F162.1's "enable/disable
/// toggles").</b> Only CREATE is owner-only; the toggle is the operator's own lever over pack content
/// too — an installed pack brief the operator wants to silence without deleting it. No pack/owner
/// distinction is enforced here at all: <see cref="SetEnabled"/> takes only <c>id</c>.</item>
/// <item><b>No If-Match ceremony on PATCH (T403b's own YAGNI call, deliberately UNLIKE
/// <see cref="AdsController.Update"/>'s If-Match-guarded sparse edit).</b> A brief's PATCH surface is
/// exactly one boolean, and flipping it is idempotent — two concurrent toggles to the SAME value never
/// lose information, and two concurrent toggles to DIFFERENT values have no "correct" winner an ETag
/// would help pick (unlike <c>AdSpotSaveRequest</c>'s content edit, where a lost field really would be
/// lost). A plain <c>PATCH {enabled}</c> is the honest shape; the ceremony <see cref="AdsController"/>
/// carries for its OWN PATCH (weak-ETag parse, 428/400/409) buys nothing here.</item>
/// <item><b>No null-forgiving operator (CONTRIBUTING.md).</b> Every store call that can return
/// <see langword="null"/> is checked with an <c>is null</c>/<c>is not null</c> pattern before its
/// result is read, the <see cref="AdsController"/> precedent one file over.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/ad-briefs")]
[AdminSurface]
[Authorize(Policy = AuthorizationPolicies.Curation)]
public sealed class AdBriefsController(
    IAdBriefStore briefStore, ISponsorStore sponsorStore, AdBriefSuggester suggester,
    IAdSpotStore spotStore, AdSpotJobService jobService, IDegradationModeReader degradationMode,
    ILogger<AdBriefsController> logger) : ControllerBase
{
    // ProblemDetails.Type tokens (the SponsorsController/JinglePackController precedent) — one per
    // distinct failure SHAPE a client might branch on.
    const string SponsorRequiredType = "sponsor_required";
    const string SponsorNotFoundType = "sponsor_not_found";
    const string DuplicateBriefType = "duplicate_brief";
    const string PackBriefReadOnlyType = "pack_brief_read_only";
    const string NoLanguageModelType = "no_language_model";
    const string SuggestionFailedType = "suggestion_failed";
    const string JobQueueFullType = "ad_job_queue_full";

    // -----------------------------------------------------------------------
    // GET /api/ad-briefs — the full, unpaged list (see the class remarks)
    // -----------------------------------------------------------------------

    /// <summary>GET /api/ad-briefs (SPEC F162.1) — every brief, pack and owner alike, newest-created
    /// first. 200 with a bare <c>AdBriefDto[]</c> — see the class remarks for why this list is
    /// deliberately unpaged. Each row carries its own <c>sponsor {id,name,paused}</c> (SPEC
    /// F171.6). <c>?sponsorId=</c> (gh-#725) narrows the list to that sponsor's briefs; the filter runs over
    /// the same unpaged read, so it trims the response, not the query.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? sponsorId, CancellationToken ct)
    {
        IEnumerable<AdBrief> briefs = await briefStore.ListAllAsync(ct);
        if (sponsorId is { } onlySponsor)
            briefs = briefs.Where(brief => brief.SponsorId == onlySponsor);

        // TWO extra round trips (ISponsorStore.ListAsync's own two queries), not one per row —
        // SponsorRepository.ListAsync's own remarks: "TWO round trips, not N+1 ... the first reads
        // every matching sponsor plus its brief/show counts via left-joined per-table subqueries; the
        // second reads every matching sponsor's own ad-spot counts grouped by state". Every sponsor's
        // id/name/paused is read once here rather than N GetAsync calls, one per brief; the
        // per-sponsor brief/show/spot-state counts ListAsync's own second round trip computes are
        // simply unused by this list, not a correctness gap.
        var sponsors = await sponsorStore.ListAsync(q: null, ct);
        var sponsorsById = sponsors.ToDictionary(row => row.Sponsor.Id, row => row.Sponsor);

        return Ok(briefs.Select(brief => ToDto(brief, SponsorDtoFor(brief.SponsorId, sponsorsById))).ToArray());
    }

    // -----------------------------------------------------------------------
    // POST /api/ad-briefs — owner brief create, 409 on a duplicate angle
    // -----------------------------------------------------------------------

    /// <summary>
    /// POST /api/ad-briefs (SPEC F162.1's add form, F171.6's sponsor-first cap; STORY-411 AC1–AC4) —
    /// creates a new owner-authored brief. Requires <c>sponsorId</c>; <c>premise</c>/<c>tone</c>/
    /// <c>structure</c> are all optional hints. 400 <c>sponsor_required</c> when <c>sponsorId</c> is
    /// missing/null; 404 <c>sponsor_not_found</c> when it names no sponsor — checked via
    /// <see cref="ISponsorStore.GetAsync"/> BEFORE <see cref="IAdBriefStore.CreateOwnerAsync"/> is ever
    /// called, so an unknown id surfaces as a clean 404 rather than the FK's own <c>23503</c> violation
    /// turning into an unhandled 500. 201 with the created row on success (review finding F2, carried
    /// forward: a bare <see cref="StatusCodeResult"/>-and-body, NOT
    /// <see cref="ControllerBase.Created(string, object)"/> — this surface deliberately ships no
    /// <c>GET /api/ad-briefs/{id}</c>, so a <c>Location</c> header naming that route would point at a
    /// 405; the row is already in hand in the response body, and <see cref="List"/> is how a caller
    /// re-reads it later); 409 <c>duplicate_brief</c> when an owner brief for this SAME sponsor AND
    /// SAME (folded) premise already exists (see the class remarks — a different premise for the same
    /// sponsor is a legal second row, SPEC F171.6). A PAUSED sponsor still accepts the brief — see the
    /// class remarks. <b>Accepts ANY <c>sponsorId</c> that resolves, including a PACK sponsor's own
    /// (<c>Station.AdBriefRepository.UninstallPackAsync</c>'s own remarks cite this precisely) — the
    /// check below is existence (<see cref="ISponsorStore.GetAsync"/>) plus
    /// paused-tolerance only, never a pack-vs-owner distinction; an owner brief can therefore land on a
    /// pack-owned sponsor exactly as freely as on an owner-authored one.</b>
    /// </summary>
    [HttpPost]
    [Consumes("application/json")]
    public async Task<IActionResult> Create([FromBody] AdBriefCreateRequest request, CancellationToken ct)
    {
        if (request.SponsorId is not { } sponsorId)
            return BadRequest(RequiredFieldProblem("sponsorId", SponsorRequiredType));

        // Resolved BEFORE the insert, not after: IAdBriefStore.CreateOwnerAsync's own INSERT would
        // otherwise fail an unknown sponsorId as a raw 23503 foreign-key violation, an unhandled
        // exception turning into a 500 rather than the clean 404 a caller-facing API owes.
        var sponsor = await sponsorStore.GetAsync(sponsorId, ct);
        if (sponsor is null)
            return NotFound(SponsorNotFoundProblem(sponsorId));

        var premise = string.IsNullOrWhiteSpace(request.Premise) ? null : request.Premise.Trim();
        var tone = string.IsNullOrWhiteSpace(request.Tone) ? null : request.Tone.Trim();
        var structure = string.IsNullOrWhiteSpace(request.Structure) ? null : request.Structure.Trim();
        var enabled = request.Enabled ?? true;

        // A PAUSED sponsor still accepts a new brief (see the class remarks) — no Sponsor.Paused check
        // here at all; pausing is an airing lever, not an editing lock.
        var created = await briefStore.CreateOwnerAsync(sponsorId, premise, tone, structure, enabled, ct);
        if (created is null)
            return Conflict(DuplicateBriefProblem(sponsor.Name));

        logger.LogInformation(
            "Ad brief created id={Id} source=owner sponsorId={SponsorId} sponsor={Sponsor}",
            created.Id, created.SponsorId, LogSanitize.Strip(sponsor.Name));

        return StatusCode(StatusCodes.Status201Created, ToDto(created, SponsorRefDto.From(sponsor)));
    }

    // -----------------------------------------------------------------------
    // POST /api/ad-briefs/suggest — one suggested premise + tone for a sponsor (gh-#691)
    // -----------------------------------------------------------------------

    /// <summary>
    /// Asks the language model for one brief for <c>sponsorId</c>, steering away from the sponsor's existing premises.
    /// Saves nothing: the admin page fills its add form and the owner decides. 400 <c>sponsor_required</c>, 404
    /// <c>sponsor_not_found</c>, 503 <c>no_language_model</c> when none is set up, 502 <c>suggestion_failed</c> when
    /// the call fails or the reply is unusable.
    /// </summary>
    [HttpPost("suggest")]
    [Consumes("application/json")]
    public async Task<IActionResult> Suggest([FromBody] AdBriefSuggestRequestBody request, CancellationToken ct)
    {
        if (request.SponsorId is not { } sponsorId)
            return BadRequest(RequiredFieldProblem("sponsorId", SponsorRequiredType));

        var sponsor = await sponsorStore.GetAsync(sponsorId, ct);
        if (sponsor is null)
            return NotFound(SponsorNotFoundProblem(sponsorId));

        var used = (await briefStore.ListAllAsync(ct))
            .Where(brief => brief.SponsorId == sponsorId && brief.Premise is not null)
            .Select(brief => brief.Premise ?? "")
            .ToList();

        var result = await suggester.SuggestAsync(
            new AdBriefSuggestRequest(sponsor.Name, sponsor.About, sponsor.Tagline, sponsor.Tone, used), ct);

        return result switch
        {
            AdBriefSuggestResult.Suggested suggested => Ok(new AdBriefSuggestionDto(suggested.Premise, suggested.Tone)),
            AdBriefSuggestResult.Failed { NoModel: true } failed => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable, Title = "Service unavailable.",
                    Type = NoLanguageModelType, Detail = failed.Reason,
                }),
            AdBriefSuggestResult.Failed failed => StatusCode(
                StatusCodes.Status502BadGateway,
                new ProblemDetails
                {
                    Status = StatusCodes.Status502BadGateway, Title = "Bad gateway.",
                    Type = SuggestionFailedType, Detail = failed.Reason,
                }),
            _ => throw new System.Diagnostics.UnreachableException($"Unhandled {nameof(AdBriefSuggestResult)} case."),
        };
    }

    // -----------------------------------------------------------------------
    // PATCH /api/ad-briefs/{id} — the enable/disable toggle, and owner-brief edits (gh-#704)
    // -----------------------------------------------------------------------

    /// <summary>
    /// PATCH /api/ad-briefs/{id} — a sparse edit, following the gh-#670 rule: an absent or null field stays
    /// as it is, and only <c>clear</c> empties one (<c>tone</c>, <c>structure</c>; the premise is required).
    /// <list type="bullet">
    /// <item><c>enabled</c> flips the toggle on any brief, pack or owner alike (SPEC F162.1).</item>
    /// <item><c>premise</c>, <c>tone</c>, <c>structure</c> and <c>clear</c> edit an OWNER brief (gh-#704). On a
    /// pack brief they are 409 <c>pack_brief_read_only</c> (a reinstall would undo the edit), and nothing is
    /// written. A premise repeating another brief of the same sponsor is 409 <c>duplicate_brief</c>.</item>
    /// </list>
    /// 200 with the updated row, its <c>sponsor {…}</c> included (SPEC F171.6); 400 when no field is given or a
    /// clear is invalid; 404 for an unknown id.
    /// </summary>
    [HttpPatch("{id:long}")]
    [Consumes("application/json")]
    public async Task<IActionResult> Patch(long id, [FromBody] AdBriefPatchRequest request, CancellationToken ct)
    {
        var premise = Blank(request.Premise);
        var tone = Blank(request.Tone);
        var structure = Blank(request.Structure);

        var (clears, clearError) = PatchClear.Resolve(request.Clear, ClearableFields, name => name switch
        {
            "tone" => tone is not null,
            "structure" => structure is not null,
            _ => false,
        });
        if (clearError is not null)
            return BadRequest(clearError);

        var editsText = premise is not null || tone is not null || structure is not null || clears != AdBriefClears.None;
        if (!editsText && request.Enabled is null)
            return BadRequest(NoFieldsProblem());

        AdBrief? updated = null;
        if (editsText)
        {
            var write = await briefStore.UpdateOwnerAsync(id, new AdBriefEdit(premise, tone, structure, clears), ct);
            switch (write.Outcome)
            {
                case AdBriefOwnerWriteOutcome.NotFound:
                    return NotFound();
                case AdBriefOwnerWriteOutcome.PackOwned:
                    return Conflict(PackBriefReadOnlyProblem(
                        "Briefs from an ad pack can't be edited — reinstalling the pack would undo it. Duplicate it to make your own copy."));
                case AdBriefOwnerWriteOutcome.DuplicatePremise:
                    return Conflict(await DuplicateBriefProblemForAsync(id, ct));
            }
            updated = write.Brief;
            if (updated is not null)
                logger.LogInformation("Ad brief edited id={Id} sponsorId={SponsorId}", updated.Id, updated.SponsorId);
        }

        if (request.Enabled is { } enabled)
            updated = await briefStore.SetEnabledAsync(id, enabled, ct);

        if (updated is null)
            return NotFound();

        // The FK on station.ad_brief.sponsor_id is NOT NULL with ON DELETE RESTRICT (db/46) — a brief
        // can never outlive its sponsor, so this read cannot legitimately come back null; the fallback
        // is defensive only, never expected to fire.
        var sponsor = await sponsorStore.GetAsync(updated.SponsorId, ct);
        return Ok(ToDto(updated, sponsor is not null ? SponsorRefDto.From(sponsor) : FallbackSponsorDto(updated.SponsorId)));
    }

    static readonly IReadOnlyDictionary<string, AdBriefClears> ClearableFields = new Dictionary<string, AdBriefClears>
    {
        ["tone"] = AdBriefClears.Tone,
        ["structure"] = AdBriefClears.Structure,
    };

    static ProblemDetails NoFieldsProblem() => new()
    {
        Status = StatusCodes.Status400BadRequest,
        Title  = "Validation error.",
        Detail = "At least one field must be present to edit.",
    };

    // -----------------------------------------------------------------------
    // DELETE /api/ad-briefs/{id} — owner briefs only (gh-#704)
    // -----------------------------------------------------------------------

    /// <summary>
    /// DELETE /api/ad-briefs/{id} (gh-#704) — removes an owner brief. 204; 404 unknown id; 409
    /// <c>pack_brief_read_only</c> on a pack brief (uninstall the pack, or turn the brief off). Spots
    /// drafted from it keep their own copy of the brief text.
    /// </summary>
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var outcome = await briefStore.DeleteOwnerAsync(id, ct);
        switch (outcome)
        {
            case AdBriefOwnerWriteOutcome.NotFound:
                return NotFound();
            case AdBriefOwnerWriteOutcome.PackOwned:
                return Conflict(PackBriefReadOnlyProblem(
                    "Briefs from an ad pack can't be deleted — turn it off, or uninstall the pack."));
        }
        logger.LogInformation("Ad brief deleted id={Id}", id);
        return NoContent();
    }

    // -----------------------------------------------------------------------
    // POST /api/ad-briefs/{id}/write-spot — a new draft, written by the station (gh-#690)
    // -----------------------------------------------------------------------

    /// <summary>
    /// POST /api/ad-briefs/{id}/write-spot (gh-#690) — creates an empty draft from the brief and queues the
    /// same write job as the spot editor's "Write it for me" (one at a time, station-wide). 202 with the
    /// draft's id; the script lands when the job finishes (or the draft shows the job's error). 404 unknown
    /// brief. 503 <c>ad_llm_unavailable</c> while the station can't reach its language model
    /// (<see cref="DegradationMode.Hard"/>, gh-#1199) — refused BEFORE the draft is created, so nothing is
    /// left behind. 429 <c>ad_job_queue_full</c> when the job queue is full — the draft stays, so the owner can
    /// write it from the Draft tab later. Never renders and never approves: the owner reviews it first.
    /// </summary>
    [HttpPost("{id:long}/write-spot")]
    public async Task<IActionResult> WriteSpot(long id, CancellationToken ct)
    {
        if (degradationMode.CurrentMode == DegradationMode.Hard)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, AdLlmUnavailableProblem.Create());

        var brief = (await briefStore.ListAllAsync(ct)).FirstOrDefault(row => row.Id == id);
        if (brief is null)
            return NotFound();

        var sponsor = await sponsorStore.GetAsync(brief.SponsorId, ct);
        if (sponsor is null)
            return NotFound(SponsorNotFoundProblem(brief.SponsorId));

        var spot = await spotStore.CreateAsync(AdBriefSpot.EmptyDraft(brief, sponsor.Name), ct);
        var enqueued = await jobService.TryEnqueueAsync(spot.Id, "write", ct);
        logger.LogInformation(
            "Ad brief {BriefId} → draft spot {SpotId}, write job {Result}", id, spot.Id, enqueued);

        if (enqueued == AdSpotJobEnqueueResult.QueueFull)
            return StatusCode(StatusCodes.Status429TooManyRequests, new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title  = "Too many requests.",
                Type   = JobQueueFullType,
                Detail = "The station is busy writing other spots. The draft is saved — use \"Write it for me\" on it in the Draft tab later.",
                Extensions = { ["spotId"] = spot.Id },
            });

        return Accepted(new AdBriefWriteSpotDto(spot.Id));
    }

    static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    async Task<ProblemDetails> DuplicateBriefProblemForAsync(long briefId, CancellationToken ct)
    {
        var brief = (await briefStore.ListAllAsync(ct)).FirstOrDefault(row => row.Id == briefId);
        var sponsor = brief is null ? null : await sponsorStore.GetAsync(brief.SponsorId, ct);
        return DuplicateBriefProblem(sponsor?.Name ?? "this sponsor");
    }

    static ProblemDetails PackBriefReadOnlyProblem(string detail) => new()
    {
        Status = StatusCodes.Status409Conflict,
        Title  = "Conflict.",
        Type   = PackBriefReadOnlyType,
        Detail = detail,
    };

    // -----------------------------------------------------------------------
    // Shared helpers
    // -----------------------------------------------------------------------

    static SponsorRefDto SponsorDtoFor(long sponsorId, IReadOnlyDictionary<long, Sponsor> sponsorsById) =>
        // station.ad_brief.sponsor_id is NOT NULL with ON DELETE RESTRICT (db/46) — every brief's
        // sponsor is always present in a full, unfiltered sponsor list; the fallback is defensive only.
        sponsorsById.TryGetValue(sponsorId, out var sponsor) ? SponsorRefDto.From(sponsor) : FallbackSponsorDto(sponsorId);

    static SponsorRefDto FallbackSponsorDto(long sponsorId) => new(sponsorId, string.Empty, false);

    static AdBriefDto ToDto(AdBrief brief, SponsorRefDto sponsor) => new(
        brief.Id, brief.PackSlug, sponsor, brief.Premise, brief.Tone, brief.Structure, brief.Enabled,
        brief.CreatedAt);

    // Folds the plain "{field} is required" 400 (PATCH's `enabled`, no Type — review LOW-3) and the
    // sponsor_required 400 (POST's `sponsorId`, Type set) into one factory: same Status/Title/Detail/
    // Extensions shape, `type` is the only axis that ever varied between the two call sites.
    static ProblemDetails RequiredFieldProblem(string field, string? type = null) => new()
    {
        Status = StatusCodes.Status400BadRequest,
        Title  = "Validation error.",
        Type   = type,
        Detail = $"{field} is required.",
        Extensions = { ["field"] = field },
    };

    static ProblemDetails SponsorNotFoundProblem(long sponsorId) => new()
    {
        Status = StatusCodes.Status404NotFound,
        Title  = "Not found.",
        Type   = SponsorNotFoundType,
        Detail = $"No sponsor with id {sponsorId} exists.",
        Extensions = { ["field"] = "sponsorId" },
    };

    static ProblemDetails DuplicateBriefProblem(string sponsorName) => new()
    {
        Status = StatusCodes.Status409Conflict,
        Title  = "Conflict.",
        Type   = DuplicateBriefType,
        Detail = $"An ad brief for {sponsorName} already exists with this premise — edit it instead of creating a second one.",
        Extensions = { ["field"] = "premise" },
    };
}
