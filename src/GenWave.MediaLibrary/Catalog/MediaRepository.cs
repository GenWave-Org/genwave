using System.Globalization;
using System.Threading.Channels;
using Dapper;
using Microsoft.Extensions.Logging;
using GenWave.Abstractions.Playout;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.Events;
using Npgsql;

namespace GenWave.MediaLibrary.Catalog;

/// <summary>
/// The in-process implementation of <see cref="IMediaCatalog"/> (PRD §4.2, SEAM 2) over the
/// <c>library</c> schema. Connection-per-query against the library's own <see cref="NpgsqlDataSource"/>
/// (built from the library_svc connection string), so it is singleton-safe with no captive dependency.
/// A query NEVER triggers a scan — it always hits the already-built catalog (PRD §5).
/// </summary>
sealed class MediaRepository(
    NpgsqlDataSource dataSource,
    ILogger<MediaRepository> logger,
    Channel<long> enrichQueue,
    ISafeScopeProvider safeScope,
    IAudiencePostureProvider audiencePosture,
    IStationEventSink? events = null)
    : IMediaCatalog, IAdminMediaLookup, IAdminMediaQuery, IAdminMediaWrite, IAdminMediaReenrichment,
      IAuthoredCatalogWriter, IMediaExplicitOverride, IMediaPurge, IAuthoredMediaSweep
{
    // MediaMutated publish seam for the admin writes (gitea-#246); no-op unless the host binds a real sink.
    readonly IStationEventSink events = events ?? NoOpStationEventSink.Instance;

    const string SelectColumns =
        "select id, path, format, state, title, duration_ms, sample_rate, channels, bitrate_kbps, " +
        "artist, album, genre, year, integrated_lufs, true_peak_dbtp, measurable, " +
        "cue_in_sec, cue_out_sec, intro_energy, outro_energy from library.media";

    // The m.-qualified playable predicate shared, byte-identical, by the three tiered
    // rotation/envelope candidate queries (GetRotationCandidateAsync, GetEnvelopeCandidateAsync,
    // GetEnvelopeCandidatePoolAsync — PLAN T232 review, extracted from three copies). NOT
    // GetRandomReadyAsync/GetRandomReadyByImagingKindAsync's own unqualified "state = 'ready' and
    // measurable and eligible and not coalesce(r.never_play, false)" text — those two alias columns
    // without the m. prefix, a different (if logically equivalent) string, so folding them in here
    // would NOT be byte-identical SQL output.
    //
    // T374 review ADVISORY (ruled in): internal, not private — Garden.MediaRotationRepository and
    // Garden.RotFindingRepository both need the SAME m./r.-aliased text and previously each carried
    // its own byte-identical copy (three total). One definition now; a future edit here can never
    // silently desync from either Garden repository's own query.
    //
    // SPEC F158.4, PLAN T395 — "and m.imaging_kind is null" is the rotation fence: every stamped
    // imaging row (liner/station_id/jingle/promo/ad) becomes structurally invisible to every
    // consumer of THIS predicate — GetRotationCandidateAsync, the envelope candidate family (via
    // EnvelopeCandidateFromWhereSql), GetRandomPlayableAsync (the /media/random-backing read), and
    // Garden.MediaRotationRepository's GetNeverAiredCountAsync/GetRotationHealthAsync, all for free,
    // by construction, with no separate edit anywhere else — "one predicate string = one seam".
    // Deliberately NOT threaded into GetRandomReadyAsync (the F4.4 safe-track floor, which hand-rolls
    // its own unqualified text and is not this constant's caller) or GetRandomReadyByImagingKindAsync
    // (which SELECTS FOR a specific imaging kind — the opposite intent).
    internal const string PlayablePredicate =
        "m.state = 'ready' and m.measurable and m.eligible and not coalesce(r.never_play, false) " +
        "and m.imaging_kind is null";

    // xmin is a Postgres system column; cast to text so Dapper maps it as a plain string. The
    // LEFT JOIN + COALESCE resolves rating state (SPEC F33.10) — an unrated row (no
    // library.media_rating row) reads the F33.2 ledger default (score 50, not flagged) rather
    // than null. Mirrors the join style S3 added to GetRandomReadyAsync/GetStatusCountsAsync.
    // xmin must be table-qualified (m.xmin) once a second real table joins in — media_rating has
    // its own xmin system column too, so the unqualified name is only resolvable pre-join.
    // rot.play_count/first_aired_at/last_aired_at (SPEC F149.5, STORY-368 AC5, PLAN T371) — the
    // detail read's own rotation facts, LEFT JOINed exactly like media_rating above: a row with no
    // library.media_rotation entry (never aired) reads plays/firstAiredAt/lastAiredAt all null,
    // never a sentinel zero/false the way score/never_play coalesce for rating (there IS no honest
    // default play count other than "no ledger row yet" — coalescing to 0 would erase that fact).
    const string SelectColumnsWithLibrary =
        "select id, library_id, path, format, state, title, duration_ms, sample_rate, channels, bitrate_kbps, " +
        "artist, album, genre, year, integrated_lufs, true_peak_dbtp, measurable, " +
        "cue_in_sec, cue_out_sec, intro_energy, outro_energy, bpm, track_energy, eligible, m.xmin::text as xmin, " +
        "coalesce(r.score, 50) as score, coalesce(r.never_play, false) as never_play, m.moods, " +
        "m.explicit, m.explicit_source, m.imaging_kind, m.show_id, " +
        "rot.play_count as plays, rot.first_aired_at, rot.last_aired_at " +
        "from library.media m left join library.media_rating r on r.media_id = m.id " +
        "left join library.media_rotation rot on rot.media_id = m.id";

    public async Task<MediaReference?> GetByIdAsync(LibraryScope scope, string mediaId, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        // The id is opaque to callers but is our bigint serialized as a string.
        if (!long.TryParse(mediaId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return null;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRow>(new CommandDefinition(
            $"{SelectColumns} where id = @id and library_id = any(@libraryIds)",
            new { id, libraryIds = scope.LibraryIds.ToArray() }, cancellationToken: ct));
        return row?.ToReference(logger);
    }

    /// <summary>
    /// SPEC F66.2 — the unscoped counterpart to <see cref="GetByIdAsync"/>: no <c>library_id</c>
    /// predicate, since the caller is recovering a fact about a track that already aired, not
    /// selecting one. Every other selection path keeps the default-deny scope discipline; this is
    /// deliberately the one read that bypasses it.
    /// </summary>
    public async Task<MediaReference?> GetByIdUnscopedAsync(string mediaId, CancellationToken ct)
    {
        if (!long.TryParse(mediaId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return null;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRow>(new CommandDefinition(
            $"{SelectColumns} where id = @id",
            new { id }, cancellationToken: ct));
        return row?.ToReference(logger);
    }

    public async Task<MediaReference?> GetRandomReadyAsync(LibraryScope scope, IReadOnlyList<string> excludeIds, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        // Only ready + measurable tracks are selectable: playout needs loudness to compute gain, so a
        // not-yet-enriched file simply isn't returned until its metadata lands (PRD §5.2). order by
        // random() is fine at homelab scale (PRD §6). The LEFT JOIN to library.media_rating supplies
        // the never_play flag (default false via COALESCE for an unrated row) so an operator's "X" on
        // this row removes it from rotation immediately (F33.6) — this predicate is the ONE place
        // never_play is enforced for main rotation; score is intentionally never referenced (F33.8).
        //
        // No ExplicitPredicate() here: this backs /internal/safe-track, the operator-curated safe scope
        // (gh-#99) — a separate universe from main rotation — and the never-silence floor must not trade
        // a curation mistake for dead air. See that method's own remarks for the full enumeration of
        // every OTHER pool-predicate query that DOES call it (T232 added a fourth:
        // GetRandomReadyByImagingKindAsync; PLAN T395 review finding-1 added a fifth,
        // GetRandomReadyAdSpotAsync — an ad read has no dead-air excuse, null being its own
        // always-legal answer, so F95.6 stays absolute there too). This method is the only caller
        // that skips it; its /media/random sibling immediately below applies it since gh-#668.
        //
        // SPEC F158.4, PLAN T395 — this predicate ALSO deliberately never gains "and imaging_kind is
        // null": this is the ONE method behind /internal/safe-track, and the F4.4 never-silence floor
        // must skip the rotation fence by design (STORY-387 AC4) — an operator-curated safe-scope row
        // stamped with an imaging kind (there is no such row today, but nothing forbids it) must still
        // answer here exactly as it always has. GetRandomPlayableAsync, immediately below, is the
        // SEPARATE, genuinely fenced sibling that backs /media/random instead.
        var exclude = ParseIds(excludeIds);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRow>(new CommandDefinition(
            $"{SelectColumns} m " +
            "left join library.media_rating r on r.media_id = m.id " +
            "where state = 'ready' and measurable and eligible and not coalesce(r.never_play, false) " +
            "and id <> all(@exclude) and library_id = any(@libraryIds) " +
            "order by random() limit 1",
            new { exclude, libraryIds = scope.LibraryIds.ToArray() }, cancellationToken: ct));
        return row?.ToReference(logger);
    }

    /// <summary>
    /// SPEC F158.4, PLAN T395 — the fenced sibling of <see cref="GetRandomReadyAsync"/>: the SAME
    /// "one random ready row, excluding recent repeats" shape, backing <c>GET /media/random</c>
    /// specifically (<c>GenWave.Host.Api.MediaEndpoints</c>), composing <see cref="PlayablePredicate"/>
    /// (m.-qualified) rather than <see cref="GetRandomReadyAsync"/>'s own hand-rolled, fence-exempt
    /// text — so an <c>imaging_kind</c>-stamped row (a liner, a station id, an ad spot) never surfaces
    /// here regardless of which library an operator scopes into <c>Station:Scope:LibraryIds</c>
    /// (STORY-387 AC1/AC2, "retro-fixing the standing imaging-in-music-scope leak"). Deliberately a
    /// NEW member rather than <see cref="GetRandomReadyAsync"/> widened in place: that method is the
    /// F4.4 safe-track floor too (<c>GET /internal/safe-track</c>), which must skip the fence by
    /// design (STORY-387 AC4) — the two endpoints cannot share one predicate any more once only one of
    /// them may see the fence.
    /// <para>
    /// <b>Posture-filtered (SPEC F95.4, gh-#668).</b> <see cref="ExplicitPredicate"/> ANDs in: a row
    /// flagged explicit is never vended under an <see cref="AudiencePosture.Everyone"/> posture. T395
    /// had deliberately kept the pre-split unfiltered behavior; that gap dated to the predicate's birth
    /// and is closed here. Unlike <see cref="GetRandomReadyAsync"/> this is not the never-silence floor,
    /// so there is no dead-air trade to make.
    /// </para>
    /// <para>
    /// Default-implemented (not abstract) on <see cref="Abstractions.IMediaCatalog"/> so this addition
    /// to a published MIT contract (<c>GenWave.Abstractions</c>) stays strictly additive — mirrors
    /// <see cref="GetRandomReadyByImagingKindAsync(LibraryScope,ImagingKind,CancellationToken)"/>'s own
    /// precedent: a pre-F158.4 implementer keeps compiling unchanged, falling back to
    /// <see cref="GetRandomReadyAsync"/>'s own (unfenced) answer until it opts in with a real override
    /// — the concrete catalog implementation in <c>GenWave.MediaLibrary</c> is the only production
    /// override.
    /// </para>
    /// </summary>
    public async Task<MediaReference?> GetRandomPlayableAsync(LibraryScope scope, IReadOnlyList<string> excludeIds, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        var exclude = ParseIds(excludeIds);
        var explicitPredicate = ExplicitPredicate();

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRow>(new CommandDefinition(
            $"""
            {SelectColumns} m
            left join library.media_rating r on r.media_id = m.id
            where {PlayablePredicate} {explicitPredicate}
              and m.id <> all(@exclude) and m.library_id = any(@libraryIds)
            order by random() limit 1
            """,
            new { exclude, libraryIds = scope.LibraryIds.ToArray() }, cancellationToken: ct));
        return row?.ToReference(logger);
    }

    /// <summary>
    /// SPEC F110.2 (STORY-301, PLAN T231) — <see cref="GetRandomReadyAsync"/>'s exact playable
    /// predicate (<c>ready + measurable + eligible + not never_play</c>) plus one more term:
    /// <c>imaging_kind = kind</c>. No <c>excludeIds</c> — idents/jingles are functional station
    /// furniture, not music, so repetition is fine (F21.11's safe-loop posture); see the interface
    /// remarks for the full rationale. Null on an empty pool or an empty <paramref name="scope"/>
    /// (default-deny) — either way, "no pool" is the drain's own template-fallback signal.
    ///
    /// <para>
    /// SPEC F95.4, PLAN T232 — <see cref="ExplicitPredicate"/> ANDs in too, unlike
    /// <see cref="GetRandomReadyAsync"/>'s own deliberate exemption one method up: THIS path is not a
    /// never-silence floor — an explicit-marked authored row simply falls through to the templated TTS
    /// fallback the same as a genuinely empty pool would, so there is no dead-air trade to make, and
    /// F95.6's "nothing explicit airs on an everyone station" stays absolute rather than gaining a
    /// second carve-out.
    /// </para>
    /// </summary>
    public async Task<MediaReference?> GetRandomReadyByImagingKindAsync(LibraryScope scope, ImagingKind kind, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        var explicitPredicate = ExplicitPredicate();

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRow>(new CommandDefinition(
            $"{SelectColumns} m " +
            "left join library.media_rating r on r.media_id = m.id " +
            "where state = 'ready' and measurable and eligible and not coalesce(r.never_play, false) " +
            "and imaging_kind = @kind and library_id = any(@libraryIds) " +
            $"{explicitPredicate} " +
            "order by random() limit 1",
            new { kind = ImagingKindTokens.ToToken(kind), libraryIds = scope.LibraryIds.ToArray() }, cancellationToken: ct));
        return row?.ToReference(logger);
    }

    /// <summary>
    /// SPEC F117.1/F117.2 (STORY-309, PLAN T250) — <see cref="GetRandomReadyByImagingKindAsync(LibraryScope,ImagingKind,CancellationToken)"/>'s
    /// show-scoped sibling (see that member's interface-level remarks for why this is a genuinely NEW
    /// member rather than that one widened in place): the SAME playable/kind/explicit predicate, plus
    /// <paramref name="showId"/> folding the WHOLE show-scope preference ladder into this ONE query,
    /// never a wider fetch narrowed afterward in C#. The WHERE clause admits a row only when its OWN
    /// <c>show_id</c> either matches <paramref name="showId"/> exactly or is NULL (station-wide) — a
    /// row scoped to a DIFFERENT show is excluded outright, so a showless drain
    /// (<paramref name="showId"/> null) can never surface one (F117.1, "scoped means scoped":
    /// <c>show_id = NULL</c> is never true in SQL, so the equality arm drops out entirely and only the
    /// <c>show_id is null</c> arm can still match). The ORDER BY adds ONE preference tier ahead of
    /// <c>random()</c> — <c>coalesce(show_id = @showId, false) desc</c> — so a ready row scoped to the
    /// CURRENT show always wins over an unscoped one when both exist, while the unscoped station-wide
    /// pool still serves as the fallback when no scoped row does (F117.2, "the station-wide pool
    /// survives"). <paramref name="showId"/> null is exactly the 3-arg sibling's own behavior for
    /// every authored row that carries no show scope (the F117.1 default an operator never opts out
    /// of by omission) — the new predicate's <c>show_id is null</c> arm always admits those regardless
    /// of what <paramref name="showId"/> a caller passes.
    /// </summary>
    public async Task<MediaReference?> GetRandomReadyByImagingKindAsync(
        LibraryScope scope, ImagingKind kind, long? showId, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        var explicitPredicate = ExplicitPredicate();

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRow>(new CommandDefinition(
            $"{SelectColumns} m " +
            "left join library.media_rating r on r.media_id = m.id " +
            "where state = 'ready' and measurable and eligible and not coalesce(r.never_play, false) " +
            "and imaging_kind = @kind and library_id = any(@libraryIds) " +
            "and (show_id = @showId or show_id is null) " +
            $"{explicitPredicate} " +
            "order by coalesce(show_id = @showId, false) desc, random() limit 1",
            new { kind = ImagingKindTokens.ToToken(kind), libraryIds = scope.LibraryIds.ToArray(), showId },
            cancellationToken: ct));
        return row?.ToReference(logger);
    }

    /// <summary>
    /// SPEC F158.5, PLAN T395 — the ads-pool read <c>Ads.LibraryAdSpotSource</c> (PLAN T396) draws
    /// from: one random <c>imaging_kind = 'ad'</c> row that is <c>ready + measurable + eligible + not
    /// never_play</c> within <paramref name="scope"/> (the operator-named ads library), excluding
    /// <paramref name="excludeIds"/> — the anti-repeat ring <c>Station:Ads:AntiRepeatWindow</c> tracks
    /// in memory (F158.5's own "the feeder precedent"), passed straight through the same way
    /// <see cref="GetRandomReadyAsync"/>'s own <c>excludeIds</c> already works. Mirrors
    /// <see cref="GetRandomReadyByImagingKindAsync(LibraryScope,ImagingKind,CancellationToken)"/>'s
    /// exact <c>ready + measurable + eligible + not never_play + imaging_kind = @kind</c> predicate
    /// shape (hand-rolled, unqualified text — NOT <see cref="PlayablePredicate"/>, which excludes
    /// every imaging row rather than selecting one kind of it) with the recency exclusion
    /// <see cref="GetRandomReadyAsync"/> already carries.
    /// <para>
    /// <b><see cref="ExplicitPredicate"/> ANDs in too (PLAN T395 review finding-1, RULED)</b>: F95.6's
    /// "nothing explicit airs on an everyone station" stays absolute for ads exactly like every other
    /// pool-predicate query on this interface — an ad read has no dead-air excuse to trade it for,
    /// since <see langword="null"/> ("no spot this break") is already
    /// <c>IAdSpotSource.GetNextSpotAsync</c>'s own always-legal answer (F158.1): excluding an
    /// explicit-flagged spot costs nothing but a fallback to the next source in
    /// <c>AdSpotPipeline</c>, never dead air. The LLM explicit-classification sweep (SPEC F95.3) can
    /// flag an authored ad row exactly like any other authored row, so this is a real, reachable case,
    /// not a defensive no-op.
    /// </para>
    /// Null on an empty pool (no ready ad after the exclusion and posture filter) or an empty
    /// <paramref name="scope"/> (default-deny) — either way "no spot" is
    /// <c>IAdSpotSource.GetNextSpotAsync</c>'s own always-legal answer (F158.1).
    /// <para>
    /// Default-implemented (not abstract) on <see cref="Abstractions.IMediaCatalog"/> so this addition
    /// to a published MIT contract (<c>GenWave.Abstractions</c>) stays strictly additive — the same
    /// DIM discipline every F110+ addition to this interface already follows: a pre-F158.5
    /// implementer keeps compiling unchanged, reporting "no pool" (null) until it opts in with a real
    /// override (the concrete catalog implementation in <c>GenWave.MediaLibrary</c> is the only
    /// production override).
    /// </para>
    /// </summary>
    public async Task<MediaReference?> GetRandomReadyAdSpotAsync(
        LibraryScope scope, IReadOnlyList<string> excludeIds, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        var explicitPredicate = ExplicitPredicate();
        var exclude = ParseIds(excludeIds);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRow>(new CommandDefinition(
            $"{SelectColumns} m " +
            "left join library.media_rating r on r.media_id = m.id " +
            "where state = 'ready' and measurable and eligible and not coalesce(r.never_play, false) " +
            "and imaging_kind = @kind and id <> all(@exclude) and library_id = any(@libraryIds) " +
            $"{explicitPredicate} " +
            "order by random() limit 1",
            new { kind = ImagingKindTokens.ToToken(ImagingKind.Ad), exclude, libraryIds = scope.LibraryIds.ToArray() },
            cancellationToken: ct));
        return row?.ToReference(logger);
    }

    /// <summary>
    /// SPEC F41.1/F41.3 — one tiered query. The playable predicate is byte-identical to
    /// <see cref="GetRandomReadyAsync"/>'s; the ORDER BY adds two preference tiers ahead of
    /// <c>random()</c>, most-binding first, so a relaxation never becomes a hard exclusion (F41.2/F41.4):
    /// <list type="number">
    /// <item>prefer an id not in <paramref name="orderedRecentIds"/> (<c>repeated_recent</c>);</item>
    /// <item>prefer an artist that does not case-insensitively match any artist among the last
    /// <paramref name="artistSeparation"/> entries of that list, resolved via a correlated subquery over
    /// those ids so no artist state lives in C# (<c>repeated_artist</c>); blank/<c>null</c> artists are
    /// exempt on both sides;</item>
    /// <item>prefer any id over the single most-recent entry (the back-to-back guard, F41.4).</item>
    /// </list>
    /// Both tier outcomes are selected alongside the row so the caller gets its relaxation flags in the
    /// same round trip. Null is returned only when the scope is empty or the playable pool is (F41.2).
    ///
    /// SPEC F95.4, STORY-250, PLAN T114 — the audience-posture exclusion threads through the SAME
    /// "byte-identical playable predicate" convention this method's own remarks describe for
    /// never-play: <see cref="audiencePosture"/> (read fresh, never cached — the F95.6 live-apply
    /// guarantee) decides whether the fragment exists in the WHERE clause at all. On
    /// <see cref="AudiencePosture.Mature"/> the fragment is omitted entirely — mirroring the empty-genre-list
    /// idiom on <see cref="GetEnvelopeCandidateAsync"/> — so "mature plays everything, unmasked" is
    /// literally "no predicate", not a predicate that always evaluates true. On
    /// <see cref="AudiencePosture.Everyone"/> the fragment excludes <c>explicit = true</c> rows only;
    /// <c>coalesce(m.explicit, false)</c> treats <c>NULL</c> (unclassified) as non-explicit, so an
    /// unclassified track still plays (unknown-is-explicit was declined at /explore).
    /// </summary>
    public async Task<RotationCandidate?> GetRotationCandidateAsync(
        LibraryScope scope, IReadOnlyList<string> orderedRecentIds, int artistSeparation, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        // orderedRecentIds is oldest-first, most-recent LAST (F41.1); tts:* ids are already stripped by
        // the Orchestrator, but any id that still fails to parse is silently dropped — mirrors
        // GetRandomReadyAsync's exclude-list parsing.
        var recentIds = ParseIds(orderedRecentIds);

        // Tier 2 only compares against the artists of the LAST artistSeparation entries; a
        // non-positive separation disables the tier by supplying an empty comparison set.
        var recentArtistIds = artistSeparation > 0
            ? recentIds.Skip(Math.Max(0, recentIds.Count - artistSeparation)).ToArray()
            : [];

        // Tier 3 is the single most-recent entry — the last element of the ordered list.
        long? mostRecentId = recentIds.Count > 0 ? recentIds[^1] : null;

        var explicitPredicate = ExplicitPredicate();

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<RotationCandidateRow>(new CommandDefinition($"""
            select
              m.id, m.path, m.format, m.state, m.title, m.duration_ms, m.sample_rate, m.channels,
              m.bitrate_kbps, m.artist, m.album, m.genre, m.year, m.integrated_lufs, m.true_peak_dbtp,
              m.measurable, m.cue_in_sec, m.cue_out_sec, m.intro_energy, m.outro_energy,
              (m.id = any(@recentIds)) as repeated_recent,
              (
                m.artist is not null and trim(m.artist) <> ''
                and exists (
                  select 1 from library.media rm
                  where rm.id = any(@recentArtistIds)
                    and rm.artist is not null and trim(rm.artist) <> ''
                    and lower(trim(rm.artist)) = lower(trim(m.artist))
                )
              ) as repeated_artist
            from library.media m
            left join library.media_rating r on r.media_id = m.id
            where {PlayablePredicate}
              and m.library_id = any(@libraryIds)
              {explicitPredicate}
            order by
              repeated_recent asc,
              repeated_artist asc,
              coalesce(m.id = @mostRecentId, false) asc,
              random()
            limit 1
            """,
            new { recentIds, recentArtistIds, mostRecentId, libraryIds = scope.LibraryIds.ToArray() },
            cancellationToken: ct));

        return row?.ToCandidate(logger);
    }

    /// <summary>
    /// SPEC F95.4, STORY-250, PLAN T114 (extended PLAN T232) — the ONE audience-posture WHERE
    /// fragment shared by every pool-predicate query this repository builds
    /// (<see cref="GetRotationCandidateAsync"/>, <see cref="GetEnvelopeCandidateAsync"/>,
    /// <see cref="GetEnvelopeCandidatePoolAsync"/>,
    /// <see cref="GetRandomReadyByImagingKindAsync(LibraryScope,ImagingKind,CancellationToken)"/> and
    /// its <see cref="GetRandomReadyByImagingKindAsync(LibraryScope,ImagingKind,long?,CancellationToken)"/>
    /// show-scoped sibling, and <see cref="GetRandomPlayableAsync"/> since gh-#668):
    /// empty (no constraint) on <see cref="AudiencePosture.Mature"/>, or
    /// <c>and not coalesce(m.explicit, false)</c> on <see cref="AudiencePosture.Everyone"/> — mirrors
    /// <see cref="GetEnvelopeCandidateAsync"/>'s own "omitted entirely, not merely always-true"
    /// genre-predicate idiom. <see cref="GetRandomReadyAsync"/> is the deliberate ONE selection path
    /// over <c>library.media</c> that does NOT call this helper — see the comment there for why.
    /// </summary>
    string ExplicitPredicate() =>
        audiencePosture.Current == AudiencePosture.Mature ? "" : "and not coalesce(m.explicit, false)";

    /// <summary>
    /// SPEC F152.2, STORY-372, PLAN T359 — the ONE by-construction WHERE fragment for a
    /// <see cref="SegmentEnvelope.Rotation"/> "deep cuts" rule, shared byte-identical by every
    /// envelope-aware candidate query that joins in <c>library.media_rotation</c> as <c>rot</c>
    /// (<see cref="GetEnvelopeCandidateAsync"/>, <see cref="GetEnvelopeCandidatePoolAsync"/>) —
    /// mirrors <see cref="PlayablePredicate"/>/<see cref="ExplicitPredicate"/>'s own "one definition,
    /// every caller shares it" idiom. <see langword="null"/> <paramref name="rotation"/> — including
    /// a both-<see langword="null"/> predicate (T356's read-path note: a genuinely empty
    /// <see cref="RotationPredicate"/> must behave exactly like no <see cref="RotationPredicate"/> at
    /// all here too) — returns <c>""</c>: the fragment is OMITTED ENTIRELY, not merely always-true,
    /// the same construction <see cref="ExplicitPredicate"/> uses on <see cref="AudiencePosture.Mature"/>.
    /// SPEC F81.2's "the envelope filters; the bias/nudge only ranks" holds by construction here: this
    /// predicate is the filter half, <see cref="EnvelopeCandidateRow.Nudge"/> the ranked half (T370),
    /// never the reverse. <see cref="GetRotationCandidateAsync"/> — the SPEC F81.6 never-silence
    /// terminal rung with no envelope at all — never calls this: there is no
    /// <see cref="SegmentEnvelope.Rotation"/> to read once the envelope itself has been relaxed away.
    /// </summary>
    internal static string RotationPredicateSql(RotationPredicate? rotation)
    {
        if (rotation is null) return "";

        var parts = new List<string>(2);
        if (rotation.MaxPlays is not null)
            parts.Add("coalesce(rot.play_count, 0) <= @maxPlays");
        if (rotation.NotAiredWithinDays is not null)
            parts.Add("(rot.last_aired_at is null or rot.last_aired_at < now() - make_interval(days => @notAiredWithinDays))");

        return parts.Count == 0 ? "" : $"and {string.Join(" and ", parts)}";
    }

    /// <summary>
    /// MED-2 (PLAN T359 review) — <see cref="GetEnvelopeCandidateAsync"/> and
    /// <see cref="GetEnvelopeCandidatePoolAsync"/> MUST filter identically: SPEC F81.5's
    /// <c>SatisfiesEnvelope</c> trust-but-verify re-check only covers genre + energy, so a rotation
    /// (or any future) predicate that drifted between the two queries would be invisible to that
    /// re-check — the persona pool could admit a row the envelope-only ladder would have excluded,
    /// or vice versa, with nothing catching it. Extracted here so there is exactly ONE place this
    /// FROM/JOIN/WHERE text is written, byte-identical for every caller by construction rather than
    /// by hand-kept copies; each caller supplies only its own genre/explicit/rotation predicate
    /// fragments and appends its own SELECT list, ORDER BY (<see cref="EnvelopeCandidateOrderBySql"/>
    /// — split out at PLAN T361 so <see cref="GetPlayCountQuantileAsync"/>'s aggregate read can share
    /// this FROM/WHERE without an ORDER BY referencing SELECT-list aliases it never projects), and
    /// LIMIT.
    /// </summary>
    static string EnvelopeCandidateFromWhereSql(string genrePredicate, string explicitPredicate, string rotationPredicate) => $"""
        from library.media m
        left join library.media_rating r on r.media_id = m.id
        left join library.media_rotation rot on rot.media_id = m.id
        where {PlayablePredicate}
          and m.library_id = any(@libraryIds)
          and (m.energy is null or (m.energy >= @energyMin and m.energy <= @energyMax))
          {genrePredicate}
          {explicitPredicate}
          {rotationPredicate}
        """;

    /// <summary>
    /// The rotation-tier ORDER BY <see cref="GetEnvelopeCandidateAsync"/> and
    /// <see cref="GetEnvelopeCandidatePoolAsync"/> append after <see cref="EnvelopeCandidateFromWhereSql"/>'s
    /// own text plus their own SELECT-list — <c>repeated_recent</c>/<c>repeated_artist</c> are aliases
    /// only THOSE two queries' own SELECT lists project, so this text is never valid appended to a
    /// query that doesn't also select them (<see cref="GetPlayCountQuantileAsync"/>'s aggregate read
    /// omits it entirely for exactly that reason).
    /// </summary>
    const string EnvelopeCandidateOrderBySql = """
        order by
          repeated_recent asc,
          repeated_artist asc,
          coalesce(m.id = @mostRecentId, false) asc,
          random()
        """;

    /// <summary>Shared recent-id parse for the tiered rotation queries (F41.1): oldest-first list of
    /// opaque string ids, any entry that fails to parse as our bigint id is silently dropped.</summary>
    static List<long> ParseIds(IReadOnlyList<string> ids)
    {
        var parsed = new List<long>(ids.Count);
        foreach (var s in ids)
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                parsed.Add(v);
        return parsed;
    }

    /// <summary>
    /// SPEC F81.4/F81.1, STORY-212 — <see cref="GetRotationCandidateAsync"/>'s exact tiered
    /// rotation-window/artist-separation query, additionally constrained by construction to
    /// <paramref name="envelope"/>. Two extra WHERE predicates are ANDed into the same single-query
    /// candidate fetch — never a wider fetch narrowed afterward in C#:
    /// <list type="bullet">
    /// <item><b>Genre allow-list</b> — omitted entirely when <see cref="SegmentEnvelope.Genres"/> is
    /// empty (F81.1's "empty Genres = all genres"); otherwise a case-insensitive
    /// <c>lower(genre) = any(...)</c> membership test, mirroring <see cref="BuildAdminWhere"/>'s
    /// <c>GenresExact</c> predicate. A <c>NULL</c> genre never matches a non-empty list — an
    /// untagged track cannot claim membership in a genre-curated envelope.</item>
    /// <item><b>Energy band</b> — <c>energy BETWEEN Min AND Max</c>, but <c>energy IS NULL</c> always
    /// passes. Decision (SPEC F81.4, documented per the task's explicit call): <c>energy</c> is a
    /// population-wide percentile that only exists once <see cref="RecomputeEnergyPercentilesAsync"/>
    /// has run since a row's last <see cref="WriteEnrichmentAsync"/> (SPEC F80.2's piggyback,
    /// batched, not per-row-instant) — a freshly enriched, fully <c>ready + measurable</c> row can
    /// legitimately have <c>NULL</c> energy for a while. Excluding it would let enrichment lag
    /// silence an otherwise-playable track, which no envelope is worth. This is the opposite call
    /// from the genre predicate above: an absent genre tag is permanently unknown, not a lag state,
    /// so it stays excluded from a constrained list.</item>
    /// </list>
    /// Both predicates compose with, rather than replace, the existing rotation-window/artist-tier
    /// ORDER BY and playable base predicate — F81.2's "the envelope filters; the bias ranks" applies
    /// one level down here too: rotation preference still orders the pool, the envelope only decides
    /// who is in it. Null is returned only when the scope is empty or the resulting
    /// envelope-and-rotation-constrained pool is (mirrors <see cref="GetRotationCandidateAsync"/>'s
    /// own never-drains contract) — the SPEC F81.6 relax-then-degrade ladder for a genuinely empty
    /// pool is the provider's job (a later task), not this query's.
    ///
    /// SPEC F95.4, STORY-250, PLAN T114 — <see cref="ExplicitPredicate"/> ANDs in the SAME
    /// audience-posture fragment <see cref="GetRotationCandidateAsync"/> does, by the same
    /// omitted-entirely-on-Mature construction.
    ///
    /// SPEC F152.2, STORY-372, PLAN T359 — <see cref="RotationPredicateSql"/> ANDs in the SAME
    /// by-construction way, reading <paramref name="envelope"/>'s own <see cref="SegmentEnvelope.Rotation"/>:
    /// this method backs every rung of the SPEC F81.6 degradation ladder
    /// (<c>GenWave.Orchestration.MusicSelectionPolicy.SelectEnvelopeLadderAsync</c>), so a rung that
    /// relaxes rotation-window/energy/genre still carries the SAME <c>Rotation</c> forward (a
    /// <c>with</c> expression never touches it) — the F152 "deep cuts" rule narrows every one of
    /// those rungs, never just the first.
    /// </summary>
    public async Task<RotationCandidate?> GetEnvelopeCandidateAsync(
        LibraryScope scope,
        IReadOnlyList<string> orderedRecentIds,
        int artistSeparation,
        SegmentEnvelope envelope,
        CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        var recentIds = ParseIds(orderedRecentIds);

        var recentArtistIds = artistSeparation > 0
            ? recentIds.Skip(Math.Max(0, recentIds.Count - artistSeparation)).ToArray()
            : [];

        long? mostRecentId = recentIds.Count > 0 ? recentIds[^1] : null;

        // Omitted entirely (not passed as a typed-null array parameter) when Genres is empty — the
        // predicate simply doesn't exist in that case, which IS "no genre constraint" by
        // construction rather than a null-check Postgres has to reason about.
        var genresLower = envelope.Genres.Count > 0
            ? envelope.Genres.Select(g => g.ToLowerInvariant()).ToArray()
            : null;
        var genrePredicate = genresLower is not null ? "and lower(m.genre) = any(@genresLower)" : "";
        var explicitPredicate = ExplicitPredicate();
        var rotationPredicate = RotationPredicateSql(envelope.Rotation);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<RotationCandidateRow>(new CommandDefinition($"""
            select
              m.id, m.path, m.format, m.state, m.title, m.duration_ms, m.sample_rate, m.channels,
              m.bitrate_kbps, m.artist, m.album, m.genre, m.year, m.integrated_lufs, m.true_peak_dbtp,
              m.measurable, m.cue_in_sec, m.cue_out_sec, m.intro_energy, m.outro_energy,
              (m.id = any(@recentIds)) as repeated_recent,
              (
                m.artist is not null and trim(m.artist) <> ''
                and exists (
                  select 1 from library.media rm
                  where rm.id = any(@recentArtistIds)
                    and rm.artist is not null and trim(rm.artist) <> ''
                    and lower(trim(rm.artist)) = lower(trim(m.artist))
                )
              ) as repeated_artist
            {EnvelopeCandidateFromWhereSql(genrePredicate, explicitPredicate, rotationPredicate)}
            {EnvelopeCandidateOrderBySql}
            limit 1
            """,
            new
            {
                recentIds, recentArtistIds, mostRecentId,
                libraryIds = scope.LibraryIds.ToArray(),
                genresLower,
                energyMin = envelope.EnergyRange.Min,
                energyMax = envelope.EnergyRange.Max,
                maxPlays = envelope.Rotation?.MaxPlays,
                notAiredWithinDays = envelope.Rotation?.NotAiredWithinDays,
            },
            cancellationToken: ct));

        return row?.ToCandidate(logger);
    }

    /// <summary>
    /// SPEC F82.2, STORY-213 (PLAN T64) — <see cref="GetEnvelopeCandidateAsync"/>'s SAME
    /// by-construction envelope+rotation-tier filtering and playable predicate, widened from
    /// <c>LIMIT 1</c> to <c>LIMIT @limit</c> so <c>GenWave.Orchestration.PersonaRanker</c> has a real
    /// candidate POOL — not one row — to score. Additionally projects <c>energy</c> (the LUFS
    /// percentile, SPEC F80.1 — <see langword="null"/> while enrichment lags, same story as this
    /// method's own energy-band WHERE predicate) and <c>moods</c> (SPEC F85.1; empty until a future
    /// mood-tagger enrichment pass lands data) onto each row — the two fields <see cref="MediaReference"/>
    /// itself does not surface that the ranker's score/taste-match formulas need.
    /// <paramref name="limit"/> is clamped to <c>[1, 200]</c>, the same ceiling <see cref="ListAsync"/>
    /// enforces, so a misconfigured <c>PersonaRanker:TopK</c> can never turn one pick into an
    /// unbounded fetch. Empty <paramref name="scope"/> short-circuits to an empty pool (default-deny),
    /// no SQL issued.
    ///
    /// SPEC F95.4, STORY-250, PLAN T114 — <see cref="ExplicitPredicate"/> ANDs in the SAME
    /// audience-posture fragment <see cref="GetRotationCandidateAsync"/>/<see cref="GetEnvelopeCandidateAsync"/>
    /// do, so the ranker's own candidate pool never sees an excluded row either — boundary bias
    /// resamples this SAME query (never a separate one), so it inherits the exclusion for free.
    ///
    /// SPEC F152.2/F151.1, STORY-372, PLAN T359 — <see cref="RotationPredicateSql"/> ANDs in the SAME
    /// by-construction "deep cuts" fragment <see cref="GetEnvelopeCandidateAsync"/> does (this IS the
    /// query that rung's persona pool draws from). Additionally PROJECTS <c>library.media_rotation</c>'s
    /// own <c>nudge</c>/<c>play_count</c> onto every row (F151.1's carrier half, T370 consumes them) —
    /// the ONE candidate query that needs the projection, since it is the only row shape that reaches
    /// <c>GenWave.Orchestration.PersonaRankCandidate</c> (via <c>RankerPersonaPickProvider.ToRankCandidate</c>);
    /// <see cref="GetEnvelopeCandidateAsync"/>'s own <see cref="RotationCandidateRow"/> shape never
    /// does, so it carries the filter half only, never the projection.
    /// </summary>
    public async Task<IReadOnlyList<EnvelopeCandidateRow>> GetEnvelopeCandidatePoolAsync(
        LibraryScope scope,
        IReadOnlyList<string> orderedRecentIds,
        int artistSeparation,
        SegmentEnvelope envelope,
        int limit,
        CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return [];

        var recentIds = ParseIds(orderedRecentIds);

        var recentArtistIds = artistSeparation > 0
            ? recentIds.Skip(Math.Max(0, recentIds.Count - artistSeparation)).ToArray()
            : [];

        long? mostRecentId = recentIds.Count > 0 ? recentIds[^1] : null;

        var genresLower = envelope.Genres.Count > 0
            ? envelope.Genres.Select(g => g.ToLowerInvariant()).ToArray()
            : null;
        var genrePredicate = genresLower is not null ? "and lower(m.genre) = any(@genresLower)" : "";
        var explicitPredicate = ExplicitPredicate();
        var rotationPredicate = RotationPredicateSql(envelope.Rotation);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<EnvelopeCandidatePoolRow>(new CommandDefinition($"""
            select
              m.id, m.path, m.format, m.state, m.title, m.duration_ms, m.sample_rate, m.channels,
              m.bitrate_kbps, m.artist, m.album, m.genre, m.year, m.integrated_lufs, m.true_peak_dbtp,
              m.measurable, m.cue_in_sec, m.cue_out_sec, m.intro_energy, m.outro_energy,
              m.energy, m.moods,
              coalesce(rot.nudge, 0) as nudge, coalesce(rot.play_count, 0) as play_count,
              (m.id = any(@recentIds)) as repeated_recent,
              (
                m.artist is not null and trim(m.artist) <> ''
                and exists (
                  select 1 from library.media rm
                  where rm.id = any(@recentArtistIds)
                    and rm.artist is not null and trim(rm.artist) <> ''
                    and lower(trim(rm.artist)) = lower(trim(m.artist))
                )
              ) as repeated_artist
            {EnvelopeCandidateFromWhereSql(genrePredicate, explicitPredicate, rotationPredicate)}
            {EnvelopeCandidateOrderBySql}
            limit @limit
            """,
            new
            {
                recentIds, recentArtistIds, mostRecentId,
                libraryIds = scope.LibraryIds.ToArray(),
                genresLower,
                energyMin = envelope.EnergyRange.Min,
                energyMax = envelope.EnergyRange.Max,
                maxPlays = envelope.Rotation?.MaxPlays,
                notAiredWithinDays = envelope.Rotation?.NotAiredWithinDays,
                limit = Math.Clamp(limit, 1, 200),
            },
            cancellationToken: ct));

        return rows.Select(r => r.ToPoolCandidate(logger)).ToList();
    }

    /// <summary>
    /// SPEC F152.4 (STORY-372, PLAN T361) — the rotation relax ladder's R2 diagnostic read:
    /// <c>percentile_disc(@quantile)</c> over <c>coalesce(rot.play_count, 0)</c> across the SAME
    /// playable/envelope set <see cref="GetEnvelopeCandidateAsync"/>/<see cref="GetEnvelopeCandidatePoolAsync"/>
    /// draw from (<see cref="EnvelopeCandidateFromWhereSql"/>'s own FROM/JOIN/WHERE, genre/energy/
    /// explicit predicates included) — with a NULL rotation predicate: the ladder's own R0/R1 bound
    /// must never leak into this read, since R2's whole point is "what does the UNCONSTRAINED pool's
    /// play-count distribution look like." <see cref="EnvelopeCandidateOrderBySql"/> is deliberately
    /// NOT appended — an aggregate query with no GROUP BY collapses to exactly one row regardless, and
    /// that ORDER BY's own <c>repeated_recent</c>/<c>repeated_artist</c> aliases are never projected
    /// here. <c>percentile_disc</c> over zero matching rows returns SQL NULL (Postgres aggregates
    /// always return one row), which maps to <see langword="null"/> here — "nothing to compute" —
    /// exactly like an empty <paramref name="scope"/>.
    /// </summary>
    public async Task<int?> GetPlayCountQuantileAsync(
        LibraryScope scope, SegmentEnvelope envelope, double quantile, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        var genresLower = envelope.Genres.Count > 0
            ? envelope.Genres.Select(g => g.ToLowerInvariant()).ToArray()
            : null;
        var genrePredicate = genresLower is not null ? "and lower(m.genre) = any(@genresLower)" : "";
        var explicitPredicate = ExplicitPredicate();

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<int?>(new CommandDefinition($"""
            select percentile_disc(@quantile) within group (order by coalesce(rot.play_count, 0))
            {EnvelopeCandidateFromWhereSql(genrePredicate, explicitPredicate, rotationPredicate: "")}
            """,
            new
            {
                quantile,
                libraryIds = scope.LibraryIds.ToArray(),
                genresLower,
                energyMin = envelope.EnergyRange.Min,
                energyMax = envelope.EnergyRange.Max,
            },
            cancellationToken: ct));
    }

    /// <summary>
    /// SPEC F152.5, STORY-373, PLAN T362 — <see cref="EnvelopeCandidateFromWhereSql"/>'s SAME
    /// playable/genre/energy/explicit set <see cref="GetEnvelopeCandidateAsync"/>/
    /// <see cref="GetEnvelopeCandidatePoolAsync"/> already draw from, this time WITH
    /// <paramref name="envelope"/>'s own <see cref="RotationPredicateSql"/> fragment INCLUDED (unlike
    /// <see cref="GetPlayCountQuantileAsync"/>'s deliberately-unconstrained read one member up) —
    /// aggregated to a plain <c>count(*)</c>, never a row fetch, so the Shows page's own "live pool
    /// size" read costs nothing beyond one index scan regardless of how large the matching set is. No
    /// ORDER BY appended, for the identical reason <see cref="GetPlayCountQuantileAsync"/>'s own
    /// remarks give: an aggregate with no GROUP BY always collapses to exactly one row.
    /// </summary>
    public async Task<int?> GetEnvelopeCandidateCountAsync(LibraryScope scope, SegmentEnvelope envelope, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return null;

        var genresLower = envelope.Genres.Count > 0
            ? envelope.Genres.Select(g => g.ToLowerInvariant()).ToArray()
            : null;
        var genrePredicate = genresLower is not null ? "and lower(m.genre) = any(@genresLower)" : "";
        var explicitPredicate = ExplicitPredicate();
        var rotationPredicate = RotationPredicateSql(envelope.Rotation);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<int>(new CommandDefinition($"""
            select count(*)::int
            {EnvelopeCandidateFromWhereSql(genrePredicate, explicitPredicate, rotationPredicate)}
            """,
            new
            {
                libraryIds = scope.LibraryIds.ToArray(),
                genresLower,
                energyMin = envelope.EnergyRange.Min,
                energyMax = envelope.EnergyRange.Max,
                maxPlays = envelope.Rotation?.MaxPlays,
                notAiredWithinDays = envelope.Rotation?.NotAiredWithinDays,
            },
            cancellationToken: ct));
    }

    public async Task<PagedResult<MediaReference>> ListAsync(LibraryScope scope, MediaQuery query, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty)
            return new PagedResult<MediaReference>([], 0, 0);

        // Hard ceiling — callers should already clamp, but defense-in-depth.
        var limit = Math.Clamp(query.Limit, 1, 200);
        var page  = Math.Max(1, query.Page);
        var offset = (page - 1) * limit;

        // Build the WHERE clause dynamically using a flag list so each predicate is optional
        // but the base predicate (library_id scope) is always present.
        var whereParts = new List<string> { "library_id = any(@libraryIds)" };

        if (query.State is not null)    whereParts.Add("state = @state");
        if (query.Artist is not null)   whereParts.Add("artist ILIKE @artist");
        if (query.Genre is not null)    whereParts.Add("genre ILIKE @genre");
        // LibraryId narrowing is already reflected in the scope by the controller; keeping
        // it here as a belt-and-suspenders exact match so the SQL mirrors the intent.
        if (query.LibraryId.HasValue)   whereParts.Add("library_id = @libraryId");
        if (query.Q is not null)        whereParts.Add("(title ILIKE @q OR artist ILIKE @q OR album ILIKE @q)");

        var where = string.Join(" and ", whereParts);

        // COUNT(*) OVER() gives us the total in a single round-trip (Postgres window function).
        var sql = $"""
            select id, path, title, duration_ms, sample_rate, channels, bitrate_kbps,
                   artist, album, genre, year, integrated_lufs, true_peak_dbtp, measurable,
                   cue_in_sec, cue_out_sec, intro_energy, outro_energy, count(*) over() as total_count
            from library.media
            where {where}
            order by id
            offset @offset limit @limit
            """;

        var parameters = new
        {
            libraryIds = scope.LibraryIds.ToArray(),
            state      = query.State,
            artist     = query.Artist is not null ? $"%{query.Artist}%" : null,
            genre      = query.Genre  is not null ? $"%{query.Genre}%"  : null,
            libraryId  = query.LibraryId,
            q          = query.Q is not null ? $"%{query.Q}%" : null,
            offset,
            limit,
        };

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<MediaRowWithCount>(new CommandDefinition(sql, parameters, cancellationToken: ct));

        var list = rows.AsList();
        if (list.Count == 0)
            return new PagedResult<MediaReference>([], 0, 0);

        var total = list[0].TotalCount;
        var pages = (int)Math.Ceiling((double)total / limit);
        var items = list.Select(r => r.ToReference(logger)).ToList();
        return new PagedResult<MediaReference>(items, total, pages);
    }

    /// <summary>
    /// The <c>GET /api/status</c> aggregate's catalog counts (SPEC F28.6) — one grouped query.
    /// <c>count(*) filter (where ...)</c> lets a single table scan produce all five numbers: the
    /// four state counts (unscoped, mirroring <c>GET /api/libraries</c>, F20.1) plus
    /// <c>playable</c>, which repeats <see cref="GetRandomReadyAsync"/>'s exact
    /// <c>state = 'ready' and measurable and eligible and not coalesce(r.never_play, false)</c>
    /// predicate scoped to <paramref name="safeScope"/> so it agrees with what
    /// <c>/internal/safe-track</c> would serve — including the F33.6 never-play exclusion, so an
    /// all-flagged SafeScope truthfully reports 0 and the F31.4/F31.5 depleted warnings fire.
    /// An empty <paramref name="safeScope"/> needs no special case: <c>library_id = any('{}')</c>
    /// matches nothing, so <c>playable</c> is naturally 0 (default-deny).
    /// <c>discovered</c> is presented as <c>enriching</c> — the operator-facing label for "awaiting
    /// or mid-enrichment" (there is no separate in-progress state; SPEC F28.6).
    /// </summary>
    public async Task<CatalogStatusCounts> GetStatusCountsAsync(LibraryScope safeScope, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<CatalogStatusCounts>(new CommandDefinition("""
            select
              count(*) filter (where state = 'ready')::int        as ready,
              count(*) filter (where state = 'discovered')::int   as enriching,
              count(*) filter (where state = 'failed')::int       as failed,
              count(*) filter (where state = 'unavailable')::int  as unavailable,
              count(*) filter (
                where state = 'ready' and measurable and eligible
                  and not coalesce(r.never_play, false)
                  and library_id = any(@libraryIds)
              )::int as playable
            from library.media m
            left join library.media_rating r on r.media_id = m.id
            """,
            new { libraryIds = safeScope.LibraryIds.ToArray() }, cancellationToken: ct));
    }

    /// <summary>
    /// <see cref="IAdminMediaQuery.GetReadyMusicCountAsync"/>'s own real query (SPEC F207.1,
    /// STORY-474, PLAN T561) — the About page's "Tracks in the library" figure: rows with
    /// <c>state = 'ready' and imaging_kind is null</c>, the SAME <c>imaging_kind is null</c> fence
    /// <see cref="PlayablePredicate"/> applies to keep authored imaging content (liner/station_id/
    /// jingle/promo/ad) out of music rotation. Unscoped, like <see cref="GetStatusCountsAsync"/>'s
    /// own <c>Ready</c> state count — see that interface member's own remarks for why. Explicit
    /// <c>::int</c> cast for the same Dapper-materialization reason <see cref="GetStatusCountsAsync"/>
    /// needs it: Postgres' <c>count(*)</c> is <c>bigint</c>.
    /// </summary>
    public async Task<int> GetReadyMusicCountAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "select count(*)::int from library.media where state = 'ready' and imaging_kind is null",
            cancellationToken: ct));
    }

    /// <summary>
    /// SPEC F52.1/F52.2 (closes gitea-#189) — distinct, non-NULL, non-blank values of <paramref name="field"/>'s
    /// backing column, grouped case-insensitively via <c>group by lower(column)</c> so "Rock"/"rock"
    /// collapse into one entry with the group's total row count (never two divided-count rows).
    /// <c>min(column)</c> picks the representative original casing — deterministic (a total order over
    /// the group's exact string values, unlike <c>mode()</c>'s implementation-defined tie-break) and
    /// simpler than an ordered-set aggregate for a facet list nobody needs "most common casing" from.
    /// Ordered by the same <c>lower(column)</c> grouping key, so ordering and grouping never disagree.
    /// Scope predicate is identical to <see cref="ListAdminAsync"/>'s (<c>library_id = any(@libraryIds)</c>);
    /// an empty scope short-circuits to an empty list without touching the database (default-deny).
    /// </summary>
    public async Task<IReadOnlyList<FacetValue>> GetFacetsAsync(FacetField field, LibraryScope scope, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty) return [];

        // The column name is drawn from a compile-time-fixed switch over a closed enum — never user
        // input — so interpolating it into the SQL string carries no injection surface.
        var column = field switch
        {
            FacetField.Artist => "artist",
            FacetField.Album  => "album",
            FacetField.Genre  => "genre",
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown facet field."),
        };

        var sql = $"""
            select min({column}) as value, count(*)::int as count
            from library.media
            where library_id = any(@libraryIds)
              and {column} is not null
              and trim({column}) <> ''
            group by lower({column})
            order by lower({column})
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<FacetValue>(new CommandDefinition(
            sql, new { libraryIds = scope.LibraryIds.ToArray() }, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<(AdminMediaDto Row, long LibraryId)?> GetByIdWithLibraryAsync(long id, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<MediaRowWithLibrary>(new CommandDefinition(
            $"{SelectColumnsWithLibrary} where id = @id",
            new { id }, cancellationToken: ct));

        if (row is null)
            return null;

        return (row.ToAdminDto(), row.LibraryId);
    }

    public Task<PagedResult<AdminMediaDto>> ListAdminAsync(LibraryScope scope, MediaQuery query, CancellationToken ct) =>
        ListAdminCoreAsync(scope, query, imaging: null, ct);

    /// <summary>PLAN T446 (STORY-427 AC1, SPEC F174.7) — the imaging-filtered overload the wizard
    /// music picker's browse rides; see <see cref="IAdminMediaQuery"/>'s own remarks on this
    /// overload for why it exists beside the unfiltered one instead of widening
    /// <see cref="MediaQuery"/>.</summary>
    public Task<PagedResult<AdminMediaDto>> ListAdminAsync(
        LibraryScope scope, MediaQuery query, ImagingBrowseFilter imaging, CancellationToken ct) =>
        ListAdminCoreAsync(scope, query, imaging, ct);

    async Task<PagedResult<AdminMediaDto>> ListAdminCoreAsync(
        LibraryScope scope, MediaQuery query, ImagingBrowseFilter? imaging, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty)
            return new PagedResult<AdminMediaDto>([], 0, 0);

        var limit = Math.Clamp(query.Limit, 1, 200);
        var page  = Math.Max(1, query.Page);
        var offset = (page - 1) * limit;

        var (where, filterParams) = BuildAdminWhere(query, scope, imaging: imaging);

        // The never-play filter is browse-only (SPEC F33.10) and deliberately NOT folded into
        // BuildAdminWhere: that helper's WHERE fragment is also used by SetEligibilityAsync,
        // BulkReassignAsync, and ScheduleBulkAsync, which UPDATE library.media directly with no
        // join to media_rating — an `r.never_play` predicate there would reference an undefined
        // alias. See MediaQuery.NeverPlay's doc for the true/absent/false semantics.
        if (query.NeverPlay is true)
            where += " and coalesce(r.never_play, false)";

        // gh-#113 — the default browse hides unavailable rows (a shrunk media mount must not bury
        // the live library under dead rows). Browse-only for the same reason as NeverPlay above:
        // the bulk write paths sharing BuildAdminWhere must keep reaching unavailable rows. An
        // explicit state filter or IncludeUnavailable=true disables the hiding — the shared rule
        // lives on MediaQuery.HidesUnavailable so this predicate and the endpoint's hidden-count
        // header can never disagree.
        if (query.HidesUnavailable)
            where += " and state <> 'unavailable'";

        filterParams.Add("offset", offset);
        filterParams.Add("limit", limit);

        // gh-#99 — rateable is projected per row against the LIVE safe scope; an empty scope's
        // empty array makes `= any(...)` false for every row, i.e. everything rateable.
        filterParams.Add("safeLibraryIds", safeScope.Current.LibraryIds.ToArray());

        var sql = $"""
            select id, path, format, state, title, duration_ms, sample_rate, channels, bitrate_kbps,
                   artist, album, genre, year, integrated_lufs, true_peak_dbtp, measurable,
                   cue_in_sec, cue_out_sec, intro_energy, outro_energy, bpm, track_energy,
                   eligible, m.xmin::text as xmin,
                   coalesce(r.score, 50) as score, coalesce(r.never_play, false) as never_play,
                   m.moods, m.explicit, m.explicit_source, m.imaging_kind, m.show_id,
                   m.jingle_role, case when m.pack_slug is not null then m.artist end as pack,
                   not (m.library_id = any(@safeLibraryIds)) as rateable,
                   count(*) over() as total_count
            from library.media m
            left join library.media_rating r on r.media_id = m.id
            where {where}
            order by id
            offset @offset limit @limit
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<MediaRowWithCount>(new CommandDefinition(sql, filterParams, cancellationToken: ct));

        var list = rows.AsList();
        if (list.Count == 0)
            return new PagedResult<AdminMediaDto>([], 0, 0);

        var total = list[0].TotalCount;
        var pages = (int)Math.Ceiling((double)total / limit);
        var items = list.Select(r => r.ToAdminDto()).ToList();
        return new PagedResult<AdminMediaDto>(items, total, pages);
    }

    /// <summary>
    /// gh-#113 — the "N unavailable tracks hidden" count for a browse whose page excluded them
    /// (<see cref="MediaQuery.HidesUnavailable"/>). Uses <see cref="BuildAdminWhere"/> plus the
    /// same never-play join/predicate as <see cref="ListAdminAsync(LibraryScope,MediaQuery,CancellationToken)"/>,
    /// so the count answers "how many MORE rows would this exact browse show with unavailable
    /// revealed" — never a differently-filtered figure. The caller only asks when no state filter
    /// is named, but a state-filtered query degrades honestly here anyway (two state predicates,
    /// zero rows).
    /// </summary>
    public Task<int> CountUnavailableAsync(LibraryScope scope, MediaQuery query, CancellationToken ct) =>
        CountUnavailableCoreAsync(scope, query, imaging: null, ct);

    /// <summary>PLAN T446 — the imaging-filtered counterpart of
    /// <see cref="ListAdminAsync(LibraryScope,MediaQuery,ImagingBrowseFilter,CancellationToken)"/>,
    /// so the "N hidden" header an imaging-filtered browse shows counts against the same filtered
    /// row set the page itself drew from.</summary>
    public Task<int> CountUnavailableAsync(
        LibraryScope scope, MediaQuery query, ImagingBrowseFilter imaging, CancellationToken ct) =>
        CountUnavailableCoreAsync(scope, query, imaging, ct);

    async Task<int> CountUnavailableCoreAsync(
        LibraryScope scope, MediaQuery query, ImagingBrowseFilter? imaging, CancellationToken ct)
    {
        // Default-deny: no scope means no access, no SQL issued.
        if (scope.IsEmpty)
            return 0;

        var (where, filterParams) = BuildAdminWhere(query, scope, imaging: imaging);

        if (query.NeverPlay is true)
            where += " and coalesce(r.never_play, false)";

        var sql = $"""
            select count(*)::int
            from library.media m
            left join library.media_rating r on r.media_id = m.id
            where {where} and state = 'unavailable'
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, filterParams, cancellationToken: ct));
    }

    // ── Explicit operator purge (IMediaPurge — gh-#113) ─────────────────────────────────────────────

    /// <summary>
    /// gh-#113 — see <see cref="IMediaPurge.PurgeUnavailableAsync"/> for the contract. One SQL
    /// statement holds the whole decision: the candidate set (unavailable longer than the window,
    /// per a non-NULL <c>unavailable_since</c>), the library total, the tripwire comparison, and
    /// the conditionally-withheld DELETE all read the same snapshot, so a concurrent scan flip can
    /// never wedge itself between "counted" and "deleted". Postgres data-modifying CTEs run
    /// exactly once regardless of whether the primary query references them — the DELETE's own
    /// WHERE (not C#) is what withholds it on a dry run or a tripped tripwire. The gh-#656
    /// operator override (<c>@confirmCount</c> equal to the candidate count) is part of that same
    /// WHERE, so it is judged against the count at execution time, not the operator's earlier dry run.
    ///
    /// Deliberately unscoped, like <see cref="GetStatusCountsAsync"/>'s state counts: purging dead
    /// rows is library management, not rotation curation — and the tripwire's denominator must be
    /// the WHOLE library for the mount-outage math to mean anything.
    ///
    /// <c>library.media_rating</c> rows follow via their <c>ON DELETE CASCADE</c> FK; every other
    /// consumer of a media id (booth log, requests) holds it as an opaque value across the schema
    /// boundary with no FK, exactly so a library-side delete never blocks (PRD §9).
    /// </summary>
    public async Task<MediaPurgeOutcome> PurgeUnavailableAsync(int olderThanDays, bool dryRun, int? confirmCount, CancellationToken ct)
    {
        // Fail-fast (csharp-best-practices): the endpoint 400s below 1 before calling; reaching
        // here with less is a programming error, never an operator input.
        ArgumentOutOfRangeException.ThrowIfLessThan(olderThanDays, 1);
        if (confirmCount is { } confirm)
            ArgumentOutOfRangeException.ThrowIfLessThan(confirm, 1);

        const string sql = """
            with candidates as (
              select id from library.media
              where state = 'unavailable'
                and unavailable_since is not null
                and unavailable_since <= now() - make_interval(days => @olderThanDays)
            ),
            total as (select count(*)::int as n from library.media),
            counted as (select count(*)::int as n from candidates),
            deleted as (
              delete from library.media m
              where @dryRun = false
                and m.id in (select id from candidates)
                and ((select n from counted) * 2 <= (select n from total)
                     or (select n from counted) = @confirmCount)
              returning m.id
            )
            select (select n from counted)              as candidates,
                   (select n from total)                as library_total,
                   (select count(*)::int from deleted)  as deleted
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var (candidates, libraryTotal, deleted) = await conn.QuerySingleAsync<(int, int, int)>(
            new CommandDefinition(sql, new { olderThanDays, dryRun, confirmCount }, cancellationToken: ct));

        if (deleted > 0)
            events.Publish(new MediaMutated("purge-unavailable", null, deleted));

        // The SQL guard compared the same two numbers; a dry run never deletes, so it never counts as confirmed.
        var confirmedByCount = !dryRun && confirmCount == candidates;
        return new MediaPurgeOutcome(candidates, libraryTotal, deleted, confirmedByCount);
    }

    // ── Shared admin WHERE builder ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// SPEC F149.5, STORY-368, PLAN T371 — <see cref="MediaQuery.NeverAired"/>/
    /// <see cref="MediaQuery.AiredBefore"/>'s own restriction: BOTH filters imply PLAYABLE
    /// (<c>state='ready'</c>, <c>measurable</c>, <c>eligible</c>, not flagged never-play, and — since
    /// PLAN T395 review finding-2 — not a stamped imaging row either (SPEC F158.4) — the same posture
    /// <c>Garden.MediaRotationRepository.GetRotationHealthAsync</c> counts by (that read composes
    /// <c>MediaRepository.PlayablePredicate</c> directly, so it already carries the fence for free),
    /// so a filtered browse never disagrees with the dashboard tile's own numbers; STORY-368 AC6).
    /// Written as a self-contained correlated subquery against <c>library.media_rating</c> — never
    /// the browse SELECT's own <c>r</c> join alias — because this WHERE fragment also feeds
    /// <see cref="SetEligibilityAsync"/>/<see cref="BulkReassignAsync"/>'s bare
    /// <c>UPDATE library.media</c> statements (see <see cref="MediaQuery.NeverPlay"/>'s own remarks
    /// for the identical undefined-alias hazard); a correlated subquery works unmodified in both the
    /// joined SELECT and the unjoined UPDATE — <c>imaging_kind is null</c> is a plain, unqualified
    /// <c>library.media</c> column reference, so it resolves in both contexts for the identical
    /// reason (deliberately NOT the m.-qualified <see cref="PlayablePredicate"/> text, which would not).
    /// </summary>
    const string RotationPlayableGuard =
        "state = 'ready' and measurable and eligible " +
        "and not coalesce((select never_play from library.media_rating nr where nr.media_id = id), false) " +
        "and imaging_kind is null";

    /// <summary>
    /// Builds the shared admin WHERE fragment and its Dapper parameters for a <see cref="MediaQuery"/>.
    /// <see cref="ListAdminAsync"/>, <see cref="SetEligibilityAsync"/>, <see cref="BulkReassignAsync"/>,
    /// and — cross-class — <see cref="MediaRatingRepository"/>'s bulk vote/never-play writes (SPEC F61,
    /// STORY-158) all call this so the predicate set exists exactly once — a future column addition
    /// only needs to be made here. Internal (not private) for that cross-class reuse: both types live
    /// in this project's <c>Catalog</c> namespace, and the WHERE fragment is pure — no state, no
    /// connection — so sharing it carries none of a shared-mutable-state coupling risk.
    ///
    /// Parameter naming note: the eligible FILTER predicate uses <c>@filterEligible</c> so callers
    /// that also need an <c>@eligible</c> SET parameter (e.g. <see cref="SetEligibilityAsync"/>)
    /// face no collision.
    ///
    /// The scope predicate (<c>library_id = any(@libraryIds)</c>) is always present and always first.
    ///
    /// <c>Year</c>/<c>Decade</c>/<c>YearMissing</c> (SPEC F49.1) are plain <c>library.media</c>
    /// column predicates — unlike <see cref="MediaQuery.NeverPlay"/> they need no join to
    /// <c>library.media_rating</c>, so they are folded in here and reach the bulk write paths too.
    /// The controller rejects (400) naming more than one of the three before a <see cref="MediaQuery"/>
    /// carrying more than one is ever built; this helper trusts that has already happened and applies
    /// whichever are set. <c>Decade</c> expands to <c>year BETWEEN Decade AND Decade+9</c> — decade
    /// alignment is validated by the controller, not here.
    ///
    /// <c>ArtistExact</c>/<c>AlbumExact</c>/<c>GenresExact</c> (SPEC F52.3/F52.4) are additive
    /// case-insensitive equality predicates (<c>lower(col) = lower(@value)</c>) landing here exactly
    /// once so <see cref="ListAdminAsync"/> and every bulk write path agree on the row set. Genres
    /// OR-match via <c>lower(genre) = any(@genresExact)</c> against a pre-lowercased array — a null or
    /// empty <c>GenresExact</c> applies no filter.
    ///
    /// <c>MoodsExact</c> (SPEC F86.8) is genre's array-column counterpart: <c>moods</c> is a
    /// <c>text[]</c>, so a scalar <c>= any(@array)</c> predicate cannot express it. Instead
    /// <c>exists (select 1 from unnest(moods) as mood where lower(mood) = any(@moodsExact))</c>
    /// case-insensitively matches ANY of the row's stored moods against ANY listed term — the two
    /// ORs the spec calls for (across the row's own moods, and across repeated <c>mood-exact</c>
    /// occurrences) in one predicate. <c>unnest(NULL::text[])</c> yields zero rows, so a
    /// null-moods (untagged) row structurally never satisfies the EXISTS once the filter is
    /// active — no separate "moods is not null" guard is needed. A null or empty <c>MoodsExact</c>
    /// applies no filter, same as <c>GenresExact</c>.
    ///
    /// Blank/whitespace-only exact values are treated as absent, not as a real (and unmatchable)
    /// equality target: a native GET form serializes every sibling filter input, so the Catalog
    /// bulk-toolbar's request body can carry <c>"albumExact":""</c> even when the operator only
    /// picked an artist — <c>lower(album) = lower('')</c> would then match nothing and zero out an
    /// otherwise-correct sweep (SPEC F52.4 smoke defect, live repro: <c>artist-exact=Queen</c> with
    /// an empty sibling <c>album-exact</c> field affected 0 of 2 matching rows). This is the single
    /// implementation point every browse + bulk write path shares, so ignoring a blank here keeps
    /// browse and bulk symmetric everywhere at once; a blank exact match is operator-meaningless
    /// regardless of layer, so ignoring it is least-astonishment. <c>GenresExact</c>/<c>MoodsExact</c>
    /// mirror this by dropping blank entries before the count check, so a list of only blanks
    /// (e.g. <c>[""]</c>) also applies no filter.
    ///
    /// <paramref name="mediaIds"/> (SPEC F153.10, PLAN T378) is deliberately a separate parameter
    /// rather than a new <see cref="MediaQuery"/> field: <see cref="MediaQuery"/> is published in the
    /// <c>GenWave.Abstractions</c> NuGet, and the id predicate is Gardener-page-only (the "Keep this
    /// one" bulk action) — it never belongs on a browse query. Non-null and non-empty ANDs in
    /// <c>id = any(@mediaIds)</c> beside every other predicate; <see langword="null"/> or empty
    /// applies no constraint, same tristate posture as the rest of this builder.
    ///
    /// <paramref name="imaging"/> (SPEC F174.7, PLAN T446) is likewise a separate parameter rather
    /// than a <see cref="MediaQuery"/> field, for the identical Abstractions-frozen reason — see
    /// <see cref="ImagingBrowseFilter"/>'s own remarks. Defaults to <see langword="null"/> so every
    /// existing call site (none of which filters by imaging kind) compiles and behaves unchanged.
    /// Non-null ANDs in <c>imaging_kind = @imagingKindFilter</c>; a non-null
    /// <see cref="ImagingBrowseFilter.JingleRole"/> additionally ANDs in
    /// <c>jingle_role = @jingleRoleFilter</c>.
    /// </summary>
    internal static (string Where, DynamicParameters Params) BuildAdminWhere(
        MediaQuery query, LibraryScope scope, IReadOnlyList<long>? mediaIds = null, ImagingBrowseFilter? imaging = null)
    {
        var parts = new List<string> { "library_id = any(@libraryIds)" };
        var mediaIdArray = mediaIds is { Count: > 0 } ? mediaIds.ToArray() : null;
        if (mediaIdArray is not null) parts.Add("id = any(@mediaIds)");
        if (imaging is not null) parts.Add("imaging_kind = @imagingKindFilter");
        if (imaging?.JingleRole is not null) parts.Add("jingle_role = @jingleRoleFilter");

        var artistExact = string.IsNullOrWhiteSpace(query.ArtistExact) ? null : query.ArtistExact;
        var albumExact  = string.IsNullOrWhiteSpace(query.AlbumExact)  ? null : query.AlbumExact;
        var genresExact = query.GenresExact?.Where(g => !string.IsNullOrWhiteSpace(g)).ToArray();
        if (genresExact is { Length: 0 }) genresExact = null;
        var moodsExact = query.MoodsExact?.Where(m => !string.IsNullOrWhiteSpace(m)).ToArray();
        if (moodsExact is { Length: 0 }) moodsExact = null;

        if (query.State is not null)    parts.Add("state = @state");
        if (query.Artist is not null)   parts.Add("artist ILIKE @artist");
        if (query.Genre is not null)    parts.Add("genre ILIKE @genre");
        if (query.LibraryId.HasValue)   parts.Add("library_id = @libraryId");
        if (query.Q is not null)        parts.Add("(title ILIKE @q OR artist ILIKE @q OR album ILIKE @q)");
        if (query.Eligible.HasValue)    parts.Add("eligible = @filterEligible");
        if (query.Year.HasValue)        parts.Add("year = @year");
        if (query.Decade.HasValue)      parts.Add("year between @decadeStart and @decadeEnd");
        if (query.YearMissing is true)  parts.Add("year is null");
        if (artistExact is not null)    parts.Add("lower(artist) = lower(@artistExact)");
        if (albumExact is not null)     parts.Add("lower(album) = lower(@albumExact)");
        if (genresExact is not null)    parts.Add("lower(genre) = any(@genresExact)");
        if (moodsExact is not null)     parts.Add("exists (select 1 from unnest(moods) as mood where lower(mood) = any(@moodsExact))");
        // SPEC F149.5 (STORY-368 AC3/AC6) — never-aired: no library.media_rotation row at all, or a
        // row whose play_count is still 0. Both branches are one NOT EXISTS: a play_count > 0 row
        // failing to exist covers "no row" AND "row present with play_count 0" in a single predicate.
        if (query.NeverAired is true)
            parts.Add($"({RotationPlayableGuard}) and not exists " +
                      "(select 1 from library.media_rotation rot where rot.media_id = id and rot.play_count > 0)");
        // SPEC F149.5 (STORY-368 AC4/AC6) — aired-before: a ledger row whose last_aired_at predates
        // @airedBefore. A never-aired row (no ledger row, or last_aired_at null) never matches — null
        // never satisfies "<" in SQL, so this is never confused with NeverAired above.
        if (query.AiredBefore.HasValue)
            parts.Add($"({RotationPlayableGuard}) and exists " +
                      "(select 1 from library.media_rotation rot where rot.media_id = id and rot.last_aired_at < @airedBefore)");

        var p = new DynamicParameters();
        p.Add("libraryIds", scope.LibraryIds.ToArray());
        p.Add("mediaIds",   mediaIdArray);
        p.Add("imagingKindFilter", imaging is not null ? ImagingKindTokens.ToToken(imaging.Kind) : null);
        p.Add("jingleRoleFilter",  imaging?.JingleRole);
        p.Add("state",      query.State);
        p.Add("artist",     query.Artist is not null ? $"%{query.Artist}%" : null);
        p.Add("genre",      query.Genre  is not null ? $"%{query.Genre}%"  : null);
        p.Add("libraryId",  query.LibraryId);
        p.Add("q",          query.Q is not null ? $"%{query.Q}%" : null);
        p.Add("filterEligible", query.Eligible);
        p.Add("year",        query.Year);
        p.Add("decadeStart", query.Decade);
        p.Add("decadeEnd",   query.Decade.HasValue ? query.Decade.Value + 9 : null);
        p.Add("artistExact", artistExact);
        p.Add("albumExact",  albumExact);
        p.Add("genresExact", genresExact?.Select(g => g.ToLowerInvariant()).ToArray());
        p.Add("moodsExact",  moodsExact?.Select(m => m.ToLowerInvariant()).ToArray());
        p.Add("airedBefore", query.AiredBefore.HasValue
            ? new DateTimeOffset(query.AiredBefore.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
            : (DateTimeOffset?)null);

        return (string.Join(" and ", parts), p);
    }

    // Postgres SQLSTATE code for foreign-key violation — mirrors AdminLibraryRepository.
    const string ForeignKeyViolation = "23503";

    // ── Admin catalog write (IAdminMediaWrite — W2) ──────────────────────────────────────────────────

    /// <summary>
    /// Sparse patch: only non-null fields are written. When any tag field (title/artist/album/genre/year)
    /// is set, <c>tags_edited_at = now()</c> is also written — the W3 sentinel that prevents
    /// re-enrichment from clobbering operator edits.
    ///
    /// <c>library_id</c> reassignment (STORY-048): when <c>patch.LibraryId</c> is set, the row is
    /// moved to that library. If the destination library does not exist, Postgres raises a
    /// foreign-key violation (23503) which is caught and mapped to
    /// <see cref="MediaWriteResult.UnknownLibraryId"/> — no application-level pre-flight SELECT is
    /// performed (common path is one round-trip; the count query only fires on violation, mirroring
    /// the AdminLibraryRepository pattern).
    ///
    /// Concurrency: the UPDATE WHERE clause includes <c>xmin = @expected::xid</c>. Scope is never part
    /// of the WHERE clause (SPEC F43.2 — scope is a curation filter, not an access gate). If 0 rows
    /// are affected, a follow-up SELECT distinguishes:
    ///   • row absent entirely → <see cref="MediaWriteResult.NotFound"/> (checked first — IDOR-safe)
    ///   • row present → version mismatch → <see cref="MediaWriteResult.Conflict"/>
    ///
    /// Returns the row's new <c>xmin</c> token and current <c>library_id</c> straight from the
    /// UPDATE's <c>RETURNING</c> clause (STORY-103; <c>LibraryId</c> added by SPEC F43.2) — no
    /// second read. The legacy plain-<c>MediaWriteResult</c> <c>UpdateAsync</c> wrapper was retired
    /// by gh-#4 (zero production callers); <see cref="UpdateCoreAsync"/> still holds the SQL so
    /// this method stays a thin outcome-shaping shell.
    /// </summary>
    public async Task<MediaUpdateOutcome> UpdateReturningVersionAsync(
        string id,
        MediaPatch patch,
        string expectedVersion,
        LibraryScope scope,
        CancellationToken ct)
    {
        var (result, newVersion, libraryId) = await UpdateCoreAsync(id, patch, expectedVersion, ct);
        if (result == MediaWriteResult.Updated)
            events.Publish(new MediaMutated("patch", ParseMediaId(id), 1));
        return new MediaUpdateOutcome(result, newVersion, libraryId);
    }

    /// <summary>Best-effort id parse for event payloads only — write paths do their own parsing.</summary>
    static long? ParseMediaId(string id) =>
        long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>
    /// The implementation behind <see cref="UpdateReturningVersionAsync"/> (its former second
    /// caller, the legacy <c>UpdateAsync</c>, was retired by gh-#4).
    /// Returns the row's post-write <c>xmin</c> and current <c>library_id</c> alongside the
    /// outcome; non-<c>Updated</c> outcomes always carry <c>null</c> for both. The library id lets
    /// endpoint-layer callers (Host project) add the <c>X-Out-Of-Scope</c> warning without a second
    /// read when the patch did not itself request a library reassignment (SPEC F43.2).
    ///
    /// No <see cref="LibraryScope"/> parameter — SPEC F43.2 repeals the source-row scope gate on
    /// this path, so the write reaches any existing row by id regardless of its current library.
    /// (The destination-out-of-scope warning on reassignment, F20.6, is unrelated and lives at the
    /// endpoint layer, which still has the caller's scope via a separate seam.)
    /// </summary>
    async Task<(MediaWriteResult Result, string? NewVersion, long? LibraryId)> UpdateCoreAsync(
        string id,
        MediaPatch patch,
        string expectedVersion,
        CancellationToken ct)
    {
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowId))
            return (MediaWriteResult.NotFound, null, null);

        // Build the SET clause from the non-null patch fields only.
        var setClauses = new List<string>();
        bool anyTagField = patch.Title is not null || patch.Artist is not null ||
                           patch.Album is not null || patch.Genre is not null ||
                           patch.Year.HasValue;

        if (patch.Title is not null)     setClauses.Add("title = @title");
        if (patch.Artist is not null)    setClauses.Add("artist = @artist");
        if (patch.Album is not null)     setClauses.Add("album = @album");
        if (patch.Genre is not null)     setClauses.Add("genre = @genre");
        if (patch.Year.HasValue)         setClauses.Add("year = @year");
        // A changed artist or title is a different search for MusicBrainz: forget the stored original year so it is looked up again.
        if (patch.Title is not null || patch.Artist is not null)
        {
            const string changed =
                "((@title is not null and title is distinct from @title) or (@artist is not null and artist is distinct from @artist))";
            setClauses.Add($"original_year = case when {changed} then null else original_year end");
            setClauses.Add($"original_year_lookup_at = case when {changed} then null else original_year_lookup_at end");
        }
        if (patch.Eligible.HasValue)     setClauses.Add("eligible = @eligible");
        if (patch.LibraryId.HasValue)    setClauses.Add("library_id = @libraryId");
        // tag sentinel: stamp tags_edited_at only for tag-column changes, not for library moves.
        if (anyTagField)                 setClauses.Add("tags_edited_at = now()");

        // A no-op patch (all nulls) is a valid 200 — no columns changed but the row must still
        // exist. The current xmin/library_id are read in this same SELECT (not a follow-up read
        // after a write, since no write happens on this path) so the no-op case can still carry a
        // fresh version and the scope-warning signal.
        if (setClauses.Count == 0)
        {
            await using var checkConn = await dataSource.OpenConnectionAsync(ct);
            var checkRow = await checkConn.QuerySingleOrDefaultAsync<(long id, string xmin, long libraryId)?>(
                new CommandDefinition(
                    "select id, xmin::text as xmin, library_id from library.media where id = @rowId",
                    new { rowId }, cancellationToken: ct));

            if (checkRow is null) return (MediaWriteResult.NotFound, null, null);
            return (MediaWriteResult.Updated, checkRow.Value.xmin, checkRow.Value.libraryId);
        }

        var setClause = string.Join(", ", setClauses);

        // xmin is a Postgres system column of type `xid` — cast the string token back to xid.
        // No scope predicate (SPEC F43.2). RETURNING the post-write xmin + library_id lets the
        // caller echo a fresh ETag and the scope-warning signal without a second round trip.
        var sql = $"""
            update library.media
            set {setClause}
            where id = @rowId
              and xmin = @expectedVersion::xid
            returning xmin::text, library_id
            """;

        var parameters = new
        {
            rowId,
            expectedVersion,
            title     = patch.Title,
            artist    = patch.Artist,
            album     = patch.Album,
            genre     = patch.Genre,
            year      = patch.Year,
            eligible  = patch.Eligible,
            libraryId = patch.LibraryId,
        };

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        (string xmin, long libraryId)? updated;
        try
        {
            updated = await conn.QuerySingleOrDefaultAsync<(string xmin, long libraryId)?>(
                new CommandDefinition(sql, parameters, cancellationToken: ct));
        }
        catch (PostgresException ex) when (ex.SqlState == ForeignKeyViolation)
        {
            // The destination library_id violates the FK on library.media.library_id — no such library.
            return (MediaWriteResult.UnknownLibraryId, null, null);
        }

        if (updated is not null) return (MediaWriteResult.Updated, updated.Value.xmin, updated.Value.libraryId);

        // 0 rows — disambiguate: is the row absent, or was it a version mismatch? Existence is
        // checked first — IDOR-safe: an unknown id always reports 404, never a signal that would
        // let a caller distinguish "wrong version" from "doesn't exist" (F43.2 preserves this
        // ordering even though scope no longer participates).
        var existing = await conn.QuerySingleOrDefaultAsync<long?>(
            new CommandDefinition(
                "select id from library.media where id = @rowId",
                new { rowId }, cancellationToken: ct));

        if (existing is null) return (MediaWriteResult.NotFound, null, null);

        // Row exists — the xmin didn't match.
        return (MediaWriteResult.Conflict, null, null);
    }

    /// <summary>
    /// Bulk-sets <c>eligible</c> on every row matching <paramref name="filter"/> within
    /// <paramref name="scope"/>. Uses <see cref="BuildAdminWhere"/> so the predicate set is
    /// identical to <see cref="ListAdminAsync"/> — the operator sees the same rows via GET
    /// before committing the bulk change via POST.
    ///
    /// Scope-bound by <c>library_id = ANY(@libraryIds)</c> — always the first predicate.
    /// Empty scope → 0, no SQL. All filter values are Npgsql parameters; no interpolation.
    ///
    /// Thin wrapper over the id-scoped overload below (T378) with <c>mediaIds: null</c> — the SQL
    /// lives exactly once.
    /// </summary>
    public Task<int> SetEligibilityAsync(
        MediaQuery filter,
        bool eligible,
        LibraryScope scope,
        CancellationToken ct) => SetEligibilityAsync(filter, null, eligible, scope, ct);

    /// <summary>
    /// The real implementation behind both <see cref="IAdminMediaWrite"/> eligibility overloads
    /// (SPEC F153.10, PLAN T378) — <paramref name="mediaIds"/> ANDs an <c>id = any(@mediaIds)</c>
    /// predicate onto <see cref="BuildAdminWhere"/>'s usual set when non-null/non-empty, letting the
    /// Gardener page's "Keep this one" bulk action flip exactly the OTHER members of a duplicate
    /// group in one all-or-nothing statement.
    /// </summary>
    public async Task<int> SetEligibilityAsync(
        MediaQuery filter,
        IReadOnlyList<long>? mediaIds,
        bool eligible,
        LibraryScope scope,
        CancellationToken ct)
    {
        // Default-deny: never touch a single row without a scope.
        if (scope.IsEmpty) return 0;

        // BuildAdminWhere uses @filterEligible for the eligible filter predicate so it cannot
        // collide with @eligible (the SET value written here).
        var (where, filterParams) = BuildAdminWhere(filter, scope, mediaIds);
        filterParams.Add("eligible", eligible);

        var sql = $"""
            update library.media
            set eligible = @eligible
            where {where}
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(new CommandDefinition(sql, filterParams, cancellationToken: ct));
        if (affected > 0)
            events.Publish(new MediaMutated("eligibility-bulk", null, affected));
        return affected;
    }

    /// <summary>
    /// Bulk-reassigns every row matching <paramref name="filter"/> within <paramref name="scope"/>
    /// to <paramref name="toLibraryId"/>. Uses <see cref="BuildAdminWhere"/> so the predicate set
    /// is identical to <see cref="ListAdminAsync"/>.
    ///
    /// Pre-validates <paramref name="toLibraryId"/> against <c>library.library</c> before issuing
    /// any UPDATE — a SELECT EXISTS fires first so an unknown destination returns <c>null</c> (→ 400)
    /// even when the filter matches zero rows (an FK violation on an empty match would never fire).
    /// The scope guard is applied AFTER the library check to keep consistent 400 semantics.
    ///
    /// Scope-bound by <c>library_id = ANY(@libraryIds)</c> — always the first WHERE predicate.
    /// Empty scope → 0, no UPDATE issued. All values are Npgsql parameters; no interpolation.
    /// </summary>
    public async Task<int?> BulkReassignAsync(
        MediaQuery filter,
        long toLibraryId,
        LibraryScope scope,
        CancellationToken ct)
    {
        // Open one connection for both the pre-validation SELECT and the UPDATE — avoids a
        // second round-trip and keeps the two operations on a shared connection lifetime.
        await using var conn = await dataSource.OpenConnectionAsync(ct);

        // Pre-validate destination library. Must run BEFORE the scope guard so that an unknown
        // toLibraryId always returns null (→ 400), even when scope is empty or filter matches nothing.
        var libraryExists = await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists(select 1 from library.library where id = @toLibraryId)",
            new { toLibraryId },
            cancellationToken: ct));

        if (!libraryExists)
            return null;

        // Default-deny: no scope = no rows to reassign, but destination was valid.
        if (scope.IsEmpty) return 0;

        // BuildAdminWhere builds the WHERE fragment and Dapper DynamicParameters for the scope +
        // filter predicates. The @toLibraryId SET parameter is distinct from any filter param names.
        var (where, filterParams) = BuildAdminWhere(filter, scope);
        filterParams.Add("toLibraryId", toLibraryId);

        var sql = $"""
            update library.media
            set library_id = @toLibraryId
            where {where}
            """;

        var affected = await conn.ExecuteAsync(new CommandDefinition(sql, filterParams, cancellationToken: ct));
        if (affected > 0)
            events.Publish(new MediaMutated("reassign-bulk", null, affected));
        return affected;
    }

    // ── Write side, used by discovery + enrichment within the library (not part of IMediaCatalog). ──

    /// <summary>Every catalog row's change-detection fingerprint, for the discovery delta pass.</summary>
    public async Task<IReadOnlyList<MediaFingerprint>> ListFingerprintsAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<MediaFingerprint>(new CommandDefinition(
            "select id, path, size_bytes, mtime, state, library_id from library.media", cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>Insert a newly discovered file (idempotent on path), returning its id. State defaults
    /// to <c>discovered</c>; a re-discovery of a known path resets it so it is re-enriched — which is
    /// a resurrection when the row was <c>unavailable</c>, so the gh-#113 stamp clears here too.</summary>
    public async Task<long> InsertDiscoveredAsync(string path, string format, long sizeBytes, DateTime mtime, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<long>(new CommandDefinition("""
            insert into library.media (path, format, size_bytes, mtime)
            values (@path, @format, @sizeBytes, @mtime)
            on conflict (path) do update set
              format = excluded.format, size_bytes = excluded.size_bytes,
              mtime = excluded.mtime, state = 'discovered', unavailable_since = null
            returning id
            """, new { path, format, sizeBytes, mtime }, cancellationToken: ct));
    }

    /// <summary>A changed file (size/mtime differs): reset to <c>discovered</c> for re-enrichment.
    /// Also the gh-#112 resurrection write, so the gh-#113 <c>unavailable_since</c> stamp clears
    /// here — a revived row must never look purge-eligible to the age filter.</summary>
    public async Task MarkDiscoveredAsync(long id, long sizeBytes, DateTime mtime, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set size_bytes = @sizeBytes, mtime = @mtime, state = 'discovered', unavailable_since = null where id = @id",
            new { id, sizeBytes, mtime }, cancellationToken: ct));
    }

    /// <summary>Files gone from disk: mark unavailable — never hard-delete (could be a transient mount
    /// issue); reconcile via the explicit operator purge (gh-#113), never automatically (PRD §5.1).
    /// <c>unavailable_since</c> stamps the transition (gh-#113) for that purge's age filter;
    /// COALESCE keeps the EARLIEST stamp if a caller ever re-marks an already-unavailable row —
    /// "unavailable since" must never creep forward while a row stays gone.</summary>
    public async Task MarkUnavailableAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set state = 'unavailable', unavailable_since = coalesce(unavailable_since, now()) where id = any(@ids)",
            new { ids = ids.ToArray() }, cancellationToken: ct));
    }

    /// <summary>The path to enrich for a media id, or null if the row has since vanished.</summary>
    public async Task<string?> GetPathAsync(long id, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "select path from library.media where id = @id", new { id }, cancellationToken: ct));
    }

    /// <summary>
    /// Ids of rows still awaiting enrichment (<c>discovered</c>) — the durable work queue.
    /// <see cref="Enrich.EnrichmentService"/> uses this on startup to recover pending work: the in-memory
    /// delta channel does not survive a restart, and discovery only re-enqueues disk deltas, so without
    /// this a backlog interrupted by a crash/redeploy would be orphaned in <c>discovered</c> forever —
    /// never enriched, never selectable (PRD §5.2).
    /// </summary>
    public async Task<IReadOnlyList<long>> ListPendingEnrichmentAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<long>(new CommandDefinition(
            "select id from library.media where state = 'discovered'", cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>Ids of ready rows where cue_analyzed_at IS NULL — backfill candidates.</summary>
    public async Task<IReadOnlyList<long>> ListBackfillCueAsync(int limit, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<long>(new CommandDefinition(
            "select id from library.media where state = 'ready' and cue_analyzed_at is null limit @limit",
            new { limit }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>Writes backfill cue result for one row; sets cue_analyzed_at unconditionally.</summary>
    public async Task WriteCueBackfillAsync(long id, CuePoints? cue, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set cue_in_sec = @cueInSec, cue_out_sec = @cueOutSec, " +
            "cue_analyzed_at = now() where id = @id",
            new { id, cueInSec = cue?.CueInSec, cueOutSec = cue?.CueOutSec },
            cancellationToken: ct));
    }

    /// <summary>
    /// Rows eligible for energy backfill: <c>state='ready'</c> with <c>energy_analyzed_at IS NULL</c>
    /// and <c>cue_analyzed_at IS NOT NULL</c> — the cue lane must have run first (SPEC F135.5) so
    /// energy is never measured over an un-trimmed file. Cue stamps its sentinel even when its
    /// analyzer throws or finds nothing, so no row can strand behind this gate. Returns id, path,
    /// and existing cue points so the energy analyzer receives the cue-trimmed windows without a
    /// second round-trip. Limited to <paramref name="limit"/> rows per tick.
    /// </summary>
    public async Task<IReadOnlyList<EnergyClaimRow>> ListEnergyClaimsAsync(int limit, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<EnergyClaimRow>(new CommandDefinition(
            "select id, path, cue_in_sec, cue_out_sec from library.media " +
            "where state = 'ready' and energy_analyzed_at is null and cue_analyzed_at is not null " +
            "limit @limit",
            new { limit }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// Writes energy analysis result for a claimed row; sets <c>energy_analyzed_at</c> unconditionally.
    /// Only the energy columns are updated — <c>integrated_lufs</c> and all other columns are untouched.
    /// </summary>
    public async Task WriteEnergyClaimAsync(long id, EnergyPoints? energy, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set intro_energy = @introEnergy, outro_energy = @outroEnergy, " +
            "energy_analyzed_at = now() where id = @id",
            new { id, introEnergy = energy?.IntroEnergy, outroEnergy = energy?.OutroEnergy },
            cancellationToken: ct));
    }

    /// <summary>
    /// Rows eligible for BPM backfill: <c>state='ready'</c> with <c>bpm_analyzed_at IS NULL</c> and
    /// <c>cue_analyzed_at IS NOT NULL</c> — the cue lane must have run first (SPEC F135.5) so BPM is
    /// never measured over an un-trimmed file. Cue stamps its sentinel even when its analyzer throws
    /// or finds nothing, so no row can strand behind this gate. Returns id, path, and existing cue
    /// points so the BPM analyzer receives the cue-trimmed windows without a second round-trip.
    /// Limited to <paramref name="limit"/> rows per tick (SPEC F46.3). Mirrors
    /// <see cref="ListEnergyClaimsAsync"/> exactly.
    /// </summary>
    public async Task<IReadOnlyList<BpmClaimRow>> ListBpmClaimsAsync(int limit, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<BpmClaimRow>(new CommandDefinition(
            "select id, path, cue_in_sec, cue_out_sec from library.media " +
            "where state = 'ready' and bpm_analyzed_at is null and cue_analyzed_at is not null " +
            "limit @limit",
            new { limit }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// Writes BPM analysis result for a claimed row; sets <c>bpm_analyzed_at</c> unconditionally —
    /// even when <paramref name="bpm"/> is <c>null</c> (indeterminate tempo), so the backfill
    /// predicate never re-claims this row (SPEC F46.1/F46.3). Only the <c>bpm</c> column is
    /// updated — all other columns are untouched.
    /// </summary>
    public async Task WriteBpmClaimAsync(long id, double? bpm, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set bpm = @bpm, bpm_analyzed_at = now() where id = @id",
            new { id, bpm },
            cancellationToken: ct));
    }

    // ── Energy percentile (SPEC F80.1/F80.2, STORY-211) ─────────────────────────────────────────────

    /// <summary>
    /// Whether any ready row's <c>integrated_lufs</c> has moved (added or changed) since <c>energy</c>
    /// was last computed for it — the F80.2 piggyback trigger. <see cref="WriteEnrichmentAsync"/>
    /// nulls <c>energy</c> unconditionally on every LUFS (re)write, so a claimable row here is exactly
    /// "a second-tier enrichment pass touched LUFS since the last recompute" — no separate bookkeeping
    /// timestamp needed. A batch that wrote no LUFS (e.g. a cue/BPM/year-lookup-only pass) leaves this
    /// false, so <see cref="EnrichmentService.RecomputeEnergyPercentileAsync"/> skips the recompute.
    /// </summary>
    public async Task<bool> HasStaleEnergyPercentilesAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists(select 1 from library.media " +
            "where state = 'ready' and integrated_lufs is not null and energy is null)",
            cancellationToken: ct));
    }

    /// <summary>
    /// Recomputes <c>energy</c> (SPEC F80.1) for the whole ready library in one set-based UPDATE:
    /// <c>percent_rank()</c> of <c>integrated_lufs</c> over the ready population. Non-ready rows are
    /// excluded from both the ranking population and the write, so a row's stale LUFS surviving a
    /// state change (e.g. to <c>unavailable</c>/<c>failed</c>) never skews another row's rank.
    /// Recomputes every ready row, not just the ones that were dirtied — a percentile is only
    /// meaningful relative to the full population, so one added/changed row shifts every other row's
    /// rank too. Idempotent: re-running with no LUFS change reproduces the same ranks.
    /// </summary>
    public async Task RecomputeEnergyPercentilesAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition("""
            with ranked as (
              select id, percent_rank() over (order by integrated_lufs) as pct
              from library.media
              where state = 'ready' and integrated_lufs is not null
            )
            update library.media m
            set energy = ranked.pct
            from ranked
            where m.id = ranked.id
            """, cancellationToken: ct));
    }

    // ── Moods (SPEC F85.1/F85.2, STORY-216) ─────────────────────────────────────────────────────

    /// <summary>
    /// Writes up to <see cref="MoodVocabulary.MaxMoodsPerTrack"/> moods for a track — the F85.1
    /// write-time vocabulary gate. Every entry of <paramref name="moods"/> is checked against
    /// <see cref="MoodVocabulary.Terms"/> and the count against the cap BEFORE any SQL is issued;
    /// a single out-of-vocabulary entry or an over-cap set rejects the WHOLE write, never a partial
    /// one — the tagger (T72) cannot invent a mood, and a rejection here is a storage-level
    /// backstop that holds regardless of what upstream parsing already filtered out.
    /// <paramref name="moods"/> may be empty (a track attempted but assigned no mood); there is no
    /// lower-bound check here — F85.4's "require ≥ 1 survivor" is the tagger's own parse-time rule
    /// for what counts as a miss, not a storage invariant this method enforces.
    /// </summary>
    public async Task<MoodWriteResult> WriteMoodsAsync(long id, IReadOnlyList<string> moods, CancellationToken ct)
    {
        if (moods.Count > MoodVocabulary.MaxMoodsPerTrack)
            return MoodWriteResult.TooManyMoods;

        foreach (var mood in moods)
            if (!MoodVocabulary.Contains(mood))
                return MoodWriteResult.UnknownMood;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set moods = @moods where id = @id",
            new { id, moods = moods.ToArray() }, cancellationToken: ct));

        return affected > 0 ? MoodWriteResult.Written : MoodWriteResult.NotFound;
    }

    /// <summary>
    /// Rows eligible for mood tagging (SPEC F85.2, T72): <c>state='ready'</c>, <c>moods IS NULL</c>,
    /// <c>mood_tag_missed_at IS NULL</c>, and both artist and title are non-blank — mirrors
    /// <see cref="ListYearLookupClaimsAsync"/>'s own F76 shape exactly (a blank tag gives the tagger
    /// nothing to describe, so it is never claimed, and never stamped either, pending an operator tag
    /// fix). Gated on <c>mood_tag_missed_at</c>, NOT the row simply having <c>moods IS NULL</c> alone —
    /// a genuine miss also leaves <c>moods</c> null, so the sentinel is what tells the two states apart
    /// (see <see cref="StampMoodTagAttemptAsync"/>). Limited to <paramref name="limit"/> rows per tick.
    /// </summary>
    public async Task<IReadOnlyList<MoodTagClaimRow>> ListMoodTagClaimsAsync(int limit, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<MoodTagClaimRow>(new CommandDefinition(
            "select id, artist, title, genre from library.media " +
            "where state = 'ready' and moods is null and mood_tag_missed_at is null " +
            "and coalesce(trim(artist), '') <> '' and coalesce(trim(title), '') <> '' " +
            "limit @limit",
            new { limit }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// Stamps the outcome of one mood-tagger attempt (SPEC F85.2, T72) — the F76 MusicBrainz
    /// etiquette pattern applied to moods. Called once per row per attempt, in ADDITION to (never
    /// instead of) <see cref="WriteMoodsAsync"/> when the tagger actually produced a non-empty,
    /// in-vocabulary mood set — <see cref="WriteMoodsAsync"/>'s own vocabulary/cap rejection remains
    /// the ONE backstop for what gets stored; this method never re-validates moods itself.
    ///
    /// <c>mood_tagged_at</c> is stamped unconditionally — success, miss, or failure — as an
    /// "attempted at" telemetry marker (mirrors <c>year_lookup_at</c>); it does not gate re-claiming
    /// on its own. <c>mood_tag_missed_at</c> — the actual re-claim gate
    /// (<see cref="ListMoodTagClaimsAsync"/>) — is stamped ONLY when <paramref name="missed"/> is
    /// true: a completed round trip that produced zero in-vocabulary survivors (SPEC F85.4). Both a
    /// failed round trip and a successfully written mood set pass <paramref name="missed"/> false —
    /// the former stays eligible and is retried next tick; the latter is naturally excluded from then
    /// on because <c>moods</c> is no longer null.
    /// </summary>
    public async Task StampMoodTagAttemptAsync(long id, bool missed, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set " +
            "mood_tagged_at = now(), " +
            "mood_tag_missed_at = case when @missed then now() else mood_tag_missed_at end " +
            "where id = @id",
            new { id, missed }, cancellationToken: ct));
    }

    /// <summary>
    /// Rows eligible for a MusicBrainz year lookup: <c>state='ready'</c>, <c>year IS NULL</c>,
    /// <c>year_lookup_missed_at IS NULL</c>, and both artist and title are non-blank (SPEC F48.3,
    /// F76.2) — a blank tag has nothing to search MusicBrainz with, so it is never claimed (and,
    /// unlike the other backfills, never gets its sentinel stamped either — it simply isn't selected
    /// by this query, pending an operator tag fix).
    ///
    /// Gated on <c>year_lookup_missed_at</c>, NOT the older <c>year_lookup_at</c> "attempted"
    /// timestamp: an endpoint failure stamps the latter (telemetry — see
    /// <see cref="WriteYearLookupResultAsync"/>) but never the former, so a row that merely hit a
    /// transient outage stays eligible and is retried next tick, while a genuine miss (a completed
    /// round trip with no confident match) is excluded permanently (SPEC F76.2's "second pass over a
    /// miss-stamped library issues zero calls"). Limited to <paramref name="limit"/> rows per tick.
    /// </summary>
    public async Task<IReadOnlyList<MusicBrainzClaimRow>> ListYearLookupClaimsAsync(int limit, CancellationToken ct)
    {
        return await ListMusicBrainzClaimsAsync("year is null and year_lookup_missed_at is null", limit, ct);
    }

    /// <summary>
    /// Writes the outcome of one MusicBrainz year lookup attempt (SPEC F48.3, F76.2).
    /// <c>year_lookup_at</c> is stamped unconditionally — success, low confidence, or failure — as an
    /// "attempted at" telemetry marker; it no longer gates re-claiming on its own (see
    /// <see cref="ListYearLookupClaimsAsync"/>). <c>year_lookup_missed_at</c> — the actual re-claim
    /// gate — is stamped ONLY for a genuine miss: <paramref name="year"/> is null AND
    /// <paramref name="callFailed"/> is <see langword="false"/> (a completed round trip that simply
    /// found no confident match). A failed round trip (<paramref name="callFailed"/> true) leaves it
    /// untouched, so the row is retried on the very next pass rather than stamped away forever — the
    /// etiquette rule this column exists to enforce (never re-asking a question already answered,
    /// while never giving up on one that was never actually asked).
    ///
    /// <paramref name="year"/> is written ONLY when the column is currently <c>null</c> — a
    /// <c>CASE</c> guard in the UPDATE itself, not a pre-read, so a concurrent write (e.g. an
    /// operator's PATCH landing between the claim and this write) can never be clobbered by a stale
    /// lookup result (SPEC F48.4). No other column, including <c>tags_edited_at</c>, is touched —
    /// this is an enrichment pass, never an operator edit.
    /// </summary>
    public async Task WriteYearLookupResultAsync(long id, int? year, bool callFailed, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set " +
            "year = case when year is null then @year else year end, " +
            "year_lookup_at = now(), " +
            "year_lookup_missed_at = " +
            "  case when @year is null and not @callFailed then now() else year_lookup_missed_at end " +
            "where id = @id",
            new { id, year, callFailed },
            cancellationToken: ct));
    }

    /// <summary>
    /// Rows eligible for an original-year lookup (gh-#1172): <c>state='ready'</c>, tagged with a <c>year</c>, never looked up
    /// (<c>original_year_lookup_at IS NULL</c>), with a non-blank artist and title. Limited to <paramref name="limit"/> rows per tick.
    /// </summary>
    public async Task<IReadOnlyList<MusicBrainzClaimRow>> ListOriginalYearClaimsAsync(int limit, CancellationToken ct)
    {
        return await ListMusicBrainzClaimsAsync("year is not null and original_year_lookup_at is null", limit, ct);
    }

    // Shared claim query for the MusicBrainz backfill passes: ready rows with a non-blank artist and
    // title, narrowed by a pass-specific predicate (a constant fragment, never caller input).
    async Task<IReadOnlyList<MusicBrainzClaimRow>> ListMusicBrainzClaimsAsync(string passPredicate, int limit, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<MusicBrainzClaimRow>(new CommandDefinition(
            "select id, artist, title, album from library.media " +
            "where state = 'ready' and " + passPredicate + " " +
            "and coalesce(trim(artist), '') <> '' and coalesce(trim(title), '') <> '' " +
            "limit @limit",
            new { limit }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// Writes the outcome of one original-year lookup (gh-#1172). A failed call writes nothing, so the row is retried next tick.
    /// A completed round trip stores <paramref name="year"/> (null on a miss) and stamps <c>original_year_lookup_at</c>.
    /// </summary>
    public async Task WriteOriginalYearResultAsync(long id, int? year, bool callFailed, CancellationToken ct)
    {
        if (callFailed)
            return;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set original_year = @year, original_year_lookup_at = now() where id = @id",
            new { id, year }, cancellationToken: ct));
    }

    /// <summary>
    /// Atomic, idempotent write of one enrichment pass; the row becomes <c>ready</c>.
    ///
    /// Tag columns (title/artist/album/album_artist/genre/track_no/year) are written ONLY when
    /// <c>tags_edited_at IS NULL</c> — i.e. the operator has not yet manually edited the row (W3
    /// sentinel). Loudness, cue, energy, and BPM columns are always (re)written; they are disjoint
    /// from the tag columns and operator edits never touch them.
    ///
    /// <c>explicit</c>/<c>explicit_source</c> (SPEC F95.2/F95.3, STORY-251, PLAN T112) are the tag
    /// pass's own — deliberately separate — write rule, gated on <c>explicit_source</c> rather than
    /// <c>tags_edited_at</c> (that sentinel is title/artist/genre's; the explicit flag's operator-wins
    /// contract lives entirely in its own source column). This doc comment is the ONE canonical
    /// statement of F95.3's classification precedence (operator &gt; tag &gt; llm) — the sweep's own
    /// write path (<see cref="WriteExplicitClassificationResultAsync"/>) enforces the SAME rule over
    /// its own, necessarily different, SQL CASE (a shared fragment would force one artificial
    /// signature onto two genuinely different UPDATE statements) and points back here rather than
    /// re-deriving it:
    /// <list type="bullet">
    /// <item><paramref name="r"/>'s <see cref="EnrichmentResult.Explicit"/> is <see langword="null"/>
    /// (this pass found no advisory tag, or an unparseable one) → BOTH columns are left completely
    /// untouched. This is the one case that is NOT a plain "always overwrite": a miss must never
    /// blank out a value a prior tag/LLM/operator pass already stamped.</item>
    /// <item><c>explicit_source</c> is currently <c>'operator'</c> → also untouched, regardless of
    /// what this pass read — F95.3's operator-always-wins rule, enforced here at the one place tag
    /// values land, not just at the (future, T115) override endpoint.</item>
    /// <item>Otherwise (a real tag value, and the row isn't operator-owned) — the tag's evidence
    /// wins: <c>explicit</c> is (re)set to the tag's value and <c>explicit_source</c> to
    /// <c>'tag'</c>, whether the prior source was <c>NULL</c>, <c>'tag'</c> (a re-scan after the
    /// file's tag changed on disk), or <c>'llm'</c> (a file tag is stronger evidence than the offline
    /// sweep's guess, so it supersedes it on the next scan/enrich pass — this method is the ONLY
    /// place that pass runs, so "re-scan stamps existing rows" falls out of the normal
    /// discovered→enrich flow with no separate backfill job).</item>
    /// </list>
    /// </summary>
    public async Task WriteEnrichmentAsync(long id, EnrichmentResult r, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition("""
            update library.media set
              duration_ms  = @DurationMs,
              sample_rate  = @SampleRate,
              channels     = @Channels,
              bitrate_kbps = @BitrateKbps,
              -- Tag columns: only overwrite when the operator has never edited them.
              -- tags_edited_at IS NULL means "never manually edited" → safe to apply file tags.
              -- Once an operator edits (tags_edited_at IS NOT NULL), file tags are ignored forever.
              title        = case when tags_edited_at is null then @Title        else title        end,
              artist       = case when tags_edited_at is null then @Artist       else artist       end,
              album        = case when tags_edited_at is null then @Album        else album        end,
              album_artist = case when tags_edited_at is null then @AlbumArtist  else album_artist end,
              genre        = case when tags_edited_at is null then @Genre        else genre        end,
              track_no     = case when tags_edited_at is null then @TrackNo      else track_no     end,
              year         = case when tags_edited_at is null then @Year         else year         end,
              -- A changed artist or title is a different search for MusicBrainz: forget the stored original year so it is looked up again.
              original_year = case when tags_edited_at is null and (title is distinct from @Title or artist is distinct from @Artist)
                                   then null else original_year end,
              original_year_lookup_at = case when tags_edited_at is null and (title is distinct from @Title or artist is distinct from @Artist)
                                             then null else original_year_lookup_at end,
              -- Advisory/explicit flag (SPEC F95.3): a miss (@Explicit is null) or an operator-owned
              -- row leaves BOTH columns untouched; otherwise the tag's value wins and stamps 'tag'.
              explicit = case
                when @Explicit is null then explicit
                when explicit_source = 'operator' then explicit
                else @Explicit
              end,
              explicit_source = case
                when @Explicit is null then explicit_source
                when explicit_source = 'operator' then explicit_source
                else 'tag'
              end,
              -- Loudness / cue / energy / bpm: always unconditional — enricher-owned, never operator-edited.
              integrated_lufs    = @IntegratedLufs,
              true_peak_dbtp     = @TruePeakDbtp,
              measurable         = @Measurable,
              cue_in_sec         = @CueInSec,
              cue_out_sec        = @CueOutSec,
              cue_analyzed_at    = @CueAnalyzedAt,
              intro_energy       = @IntroEnergy,
              outro_energy       = @OutroEnergy,
              energy_analyzed_at = @EnergyAnalyzedAt,
              bpm                = @Bpm,
              bpm_analyzed_at    = @BpmAnalyzedAt,
              -- energy (SPEC F80.1/F80.2, STORY-211): the LUFS-percentile column, NOT the
              -- intro_energy/outro_energy above. Nulled unconditionally every time integrated_lufs is
              -- (re)written — added or changed — so this row is picked up by
              -- HasStaleEnergyPercentilesAsync the next time the enrichment second tier checks for a
              -- population that has moved (RecomputeEnergyPercentilesAsync recomputes the whole ready
              -- library in one pass; a single row's own energy is meaningless until that pass runs).
              energy      = null,
              state       = 'ready',
              enriched_at = now()
            where id = @id
            """,
            new
            {
                id,
                r.DurationMs, r.SampleRate, r.Channels, r.BitrateKbps,
                r.Title, r.Artist, r.Album, r.AlbumArtist, r.Genre, r.TrackNo, r.Year,
                r.Explicit,
                r.IntegratedLufs, r.TruePeakDbtp, r.Measurable,
                r.CueInSec, r.CueOutSec, r.CueAnalyzedAt,
                r.IntroEnergy, r.OutroEnergy, r.EnergyAnalyzedAt,
                r.Bpm, r.BpmAnalyzedAt,
            },
            cancellationToken: ct));
    }

    // ── Explicit classification sweep (SPEC F95.3, STORY-251, T113) ─────────────────────────────────

    /// <summary>
    /// Rows eligible for the explicit-classification LLM sweep: <c>state='ready'</c>,
    /// <c>explicit IS NULL</c>, <c>explicit_llm_missed_at IS NULL</c>, and both artist and title are
    /// non-blank — mirrors <see cref="ListMoodTagClaimsAsync"/>'s exact F76 shape, one column pair
    /// later.
    ///
    /// <c>explicit IS NULL</c> is doing double duty here, and deliberately so: every write path that
    /// ever sets <c>explicit_source</c> (tag, llm, operator) also sets <c>explicit</c> to a real value
    /// in the SAME statement, so a row is NEVER "sourced but still null". This one predicate is
    /// therefore ALSO the entire enforcement of "already-classified rows are not re-asked" and "the
    /// operator's value is never overwritten" (SPEC F95.3's precedence, canonically stated at
    /// <see cref="WriteEnrichmentAsync"/>) — no separate <c>explicit_source</c> check is needed at
    /// the claim step.
    /// </summary>
    public async Task<IReadOnlyList<ExplicitClassificationClaimRow>> ListExplicitClassificationClaimsAsync(int limit, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<ExplicitClassificationClaimRow>(new CommandDefinition(
            "select id, artist, title from library.media " +
            "where state = 'ready' and explicit is null and explicit_llm_missed_at is null " +
            "and coalesce(trim(artist), '') <> '' and coalesce(trim(title), '') <> '' " +
            "limit @limit",
            new { limit }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// Writes the outcome of one explicit-classification sweep attempt (SPEC F95.3, STORY-251, T113)
    /// — atomically, never a partial write:
    /// <list type="bullet">
    /// <item>A confident yes/no (<paramref name="verdict"/> not null) sets <c>explicit</c> +
    /// <c>explicit_source = 'llm'</c> in the SAME statement — but ONLY when the column is CURRENTLY
    /// <c>NULL</c> at the moment this UPDATE runs (a <c>CASE</c> guard reading the live row, not a
    /// pre-read — mirrors <see cref="WriteYearLookupResultAsync"/>'s own SPEC F48.4 race guard), so a
    /// concurrent tag pass or operator override landing between the claim and this write can never be
    /// clobbered by a stale sweep result. No missed-at stamp is needed for a written verdict — moving
    /// <c>explicit</c> off <c>NULL</c> already excludes the row from
    /// <see cref="ListExplicitClassificationClaimsAsync"/> going forward, mirroring how a written mood
    /// set needs no miss stamp of its own.</item>
    /// <item>A genuine "unknown" (<paramref name="verdict"/> null — a completed round trip that
    /// simply couldn't tell) stamps ONLY <c>explicit_llm_missed_at</c>;
    /// <c>explicit</c>/<c>explicit_source</c> stay <c>NULL</c>/<c>NULL</c> — a real miss the sweep
    /// must never re-ask.</item>
    /// </list>
    /// A failed round trip is never passed here at all (the F76 etiquette pattern: failed != missed)
    /// — <see cref="Enrich.EnrichmentService.BackfillExplicitClassificationAsync"/>'s own loop skips
    /// this call entirely on that outcome, leaving the row eligible and retried on the very next tick.
    /// </summary>
    public async Task WriteExplicitClassificationResultAsync(long id, bool? verdict, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set " +
            "explicit = case when explicit is null and @verdict is not null then @verdict else explicit end, " +
            "explicit_source = case when explicit is null and @verdict is not null then 'llm' else explicit_source end, " +
            "explicit_llm_missed_at = " +
            "  case when @verdict is null then now() else explicit_llm_missed_at end " +
            "where id = @id",
            new { id, verdict }, cancellationToken: ct));
    }

    // ── Operator override (IMediaExplicitOverride — SPEC F95.3, F95.5, STORY-251, PLAN T115) ───────

    /// <summary>
    /// Sets or clears the operator's explicit-classification override — one UPDATE, every touched
    /// column written atomically:
    /// <list type="bullet">
    /// <item><paramref name="explicitValue"/> is <see langword="null"/> (CLEAR) — wipes
    /// <c>explicit</c>, <c>explicit_source</c>, AND <c>explicit_llm_missed_at</c> back to
    /// <see langword="null"/> in the same statement. This releases the row: the tag pass
    /// (<see cref="WriteEnrichmentAsync"/>) may reclassify it on its next scan/enrich, and
    /// <see cref="ListExplicitClassificationClaimsAsync"/>'s <c>explicit_llm_missed_at is null</c>
    /// arm lets the LLM sweep re-ask it too — a clear is not merely "forget the verdict", it is
    /// "let every other source have another turn".</item>
    /// <item>Otherwise — stamps <c>explicit = @explicitValue</c>, <c>explicit_source = 'operator'</c>
    /// UNCONDITIONALLY. No CASE guard reading the row's current source is needed here (unlike
    /// <see cref="WriteEnrichmentAsync"/> and <see cref="WriteExplicitClassificationResultAsync"/>,
    /// which both defer to an existing 'operator' row before writing): this write IS the top of
    /// F95.3's precedence (operator &gt; tag &gt; llm) — it beats everything by definition, so there
    /// is nothing to defer to. <c>explicit_llm_missed_at</c> is left untouched on this branch: the
    /// row already leaves <see cref="ListExplicitClassificationClaimsAsync"/>'s claim query the
    /// moment <c>explicit</c> moves off <c>NULL</c>, exactly like a written LLM verdict.</item>
    /// </list>
    /// Unknown id → <see cref="ExplicitOverrideResult.NotFound"/>, nothing written (IDOR-safe — an
    /// unknown id is the only outcome a caller can observe; no row state ever leaks). F95.5's
    /// never-play orthogonality needs no guard here: <c>never_play</c> lives in the separate
    /// <c>library.media_rating</c> table, which this statement never touches.
    /// </summary>
    public async Task<ExplicitOverrideOutcome> SetExplicitOverrideAsync(long mediaId, bool? explicitValue, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<(bool? Explicit, string? ExplicitSource)?>(new CommandDefinition(
            """
            update library.media set
              explicit = @explicitValue,
              explicit_source = case when @explicitValue is null then null else 'operator' end,
              explicit_llm_missed_at =
                case when @explicitValue is null then null else explicit_llm_missed_at end
            where id = @mediaId
            returning explicit, explicit_source
            """,
            new { mediaId, explicitValue }, cancellationToken: ct));

        if (row is null)
            return new ExplicitOverrideOutcome(ExplicitOverrideResult.NotFound, null, null);

        events.Publish(new MediaMutated("explicit-override", mediaId, 1));
        return new ExplicitOverrideOutcome(ExplicitOverrideResult.Updated, row.Value.Explicit, row.Value.ExplicitSource);
    }

    /// <summary>A per-file enrichment failure: isolated, never crashes the worker (PRD §5.2).</summary>
    public async Task MarkFailedAsync(long id, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set state = 'failed', enriched_at = now() where id = @id",
            new { id }, cancellationToken: ct));
    }

    // ── Authored insert (IAuthoredCatalogWriter — F27.1/F27.2/F27.8, STORY-076) ──────────────────

    /// <summary>
    /// Lands <paramref name="insert"/> directly in <c>state='ready'</c> — one INSERT, no enricher
    /// round-trip. <c>tags_edited_at</c> and every <c>*_analyzed_at</c>/lookup sentinel
    /// (<c>cue_analyzed_at</c>, <c>energy_analyzed_at</c>, <c>bpm_analyzed_at</c>, <c>year_lookup_at</c>,
    /// <c>year_lookup_missed_at</c>) are stamped unconditionally in the same statement:
    /// <list type="bullet">
    /// <item><c>tags_edited_at</c> freezes the brand tags exactly like an operator edit (F18.3) —
    /// re-scan/backfill never overwrites them.</item>
    /// <item><c>cue_analyzed_at</c> / <c>energy_analyzed_at</c> / <c>bpm_analyzed_at</c> are set
    /// whether or not the analyzer found boundaries/energy/tempo, so the F13/F17/STORY-142 backfill
    /// predicates (<c>*_analyzed_at IS NULL</c>) never re-claim this row — mirrors what
    /// <see cref="WriteEnrichmentAsync"/> does for a scanned file's first enrichment pass. Authored
    /// rows are TTS/jingle content: aubio has no tempo to find, so <c>bpm</c> itself stays null
    /// (attempted-not-applicable, same shape as cue/energy).</item>
    /// <item><c>year_lookup_at</c> AND <c>year_lookup_missed_at</c> are likewise stamped
    /// unconditionally (<c>year</c> stays null) — authored station patter/jingles are never
    /// real-world releases, so they must never be sent to MusicBrainz; without both stamps the F76.2
    /// claim predicate (<c>year IS NULL AND year_lookup_missed_at IS NULL</c> + non-blank
    /// artist/title) would claim every authored row exactly once, leaking its (station-authored)
    /// artist/title to an external service (X5 review finding — the same invariant
    /// <c>bpm_analyzed_at</c> protects, applied to the fourth/fifth sentinel).</item>
    /// </list>
    /// An unknown <see cref="AuthoredMediaInsert.LibraryId"/> is rejected by the existing foreign key
    /// on <c>library.media.library_id</c> — the exception is intentionally left unmapped; the single
    /// statement means a rejected insert has already written nothing.
    /// </summary>
    public async Task<long> InsertAuthoredAsync(AuthoredMediaInsert insert, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<long>(new CommandDefinition("""
            insert into library.media (
              path, format, size_bytes, mtime, state, library_id,
              duration_ms, sample_rate, channels, bitrate_kbps,
              title, artist, tags_edited_at,
              integrated_lufs, true_peak_dbtp, measurable,
              cue_in_sec, cue_out_sec, cue_analyzed_at,
              intro_energy, outro_energy, energy_analyzed_at,
              bpm_analyzed_at,
              year_lookup_at,
              year_lookup_missed_at,
              enriched_at,
              imaging_kind, show_id, eligible
            ) values (
              @path, @format, @sizeBytes, @mtime, 'ready', @libraryId,
              @durationMs, @sampleRate, @channels, @bitrateKbps,
              @title, @artist, now(),
              @integratedLufs, @truePeakDbtp, @measurable,
              @cueInSec, @cueOutSec, now(),
              @introEnergy, @outroEnergy, now(),
              now(),
              now(),
              now(),
              now(),
              @imagingKind, @showId, @eligible
            )
            returning id
            """,
            new
            {
                path = insert.Path,
                format = insert.Format,
                sizeBytes = insert.SizeBytes,
                mtime = insert.Mtime,
                libraryId = insert.LibraryId,
                durationMs = insert.DurationMs,
                sampleRate = insert.SampleRate,
                channels = insert.Channels,
                bitrateKbps = insert.BitrateKbps,
                title = insert.Tags.Title,
                artist = insert.Tags.Artist,
                integratedLufs = insert.Loudness.IntegratedLufs,
                truePeakDbtp = insert.Loudness.TruePeakDbtp,
                measurable = insert.Loudness.Measurable,
                cueInSec = insert.Cue?.CueInSec,
                cueOutSec = insert.Cue?.CueOutSec,
                introEnergy = insert.Energy?.IntroEnergy,
                outroEnergy = insert.Energy?.OutroEnergy,
                // gh-#149 — the Station Imaging content kind, always stamped for authored rows
                // (scanned rows stay NULL). SPEC F110.2 (PLAN T231) was the first selection reader —
                // see GetRandomReadyByImagingKindAsync's own imaging_kind = @kind predicate — and
                // SPEC F158.1/F158.5 (PLAN T395/T396) added Ad's own selector
                // (GetRandomReadyAdSpotAsync). Every kind is now READ by at least one query: every
                // non-null kind (Liner/StationId/Jingle/Promo/Ad alike) is additionally excluded from
                // music rotation by construction via PlayablePredicate's "and imaging_kind is null"
                // fence (SPEC F158.4) — "unread until its own selector lands" no longer describes any
                // kind stamped through this insert.
                imagingKind = ImagingKindTokens.ToToken(insert.Kind),
                // SPEC F117.1, STORY-313, PLAN T246 — the show scope the authoring UI's picker chose;
                // null (the default) is station-wide. No FK, no validation here — see
                // AuthoredMediaInsert.ShowId's own remarks.
                showId = insert.ShowId,
                // SPEC F161.3, STORY-391, PLAN T401 — defaults true (every pre-F161 caller lands
                // immediately airable, unchanged); an ad-spot render passes false so the row cannot
                // air until SetEligibleAsync below confirms the caller's own bookkeeping caught up
                // (see that method's own remarks for the full two-round-trip ordering).
                eligible = insert.Eligible,
            },
            cancellationToken: ct));
    }

    /// <summary>
    /// <see cref="IAuthoredCatalogWriter.SetEligibleAsync"/> — sets <c>eligible</c> directly on the
    /// row <paramref name="mediaId"/> names (widened at T401 review F7 to carry the value both
    /// directions: the F161.3 authored-tail flip to true, and F159.3's own refresh-retire flip to
    /// false). Unconditional on the row's CURRENT eligible value (no guarded FROM-state, unlike
    /// <c>station.ad_spot</c>'s own transitions): this column carries no state machine of its own
    /// here, so "set eligible to X" is the whole contract. Total: a <paramref name="mediaId"/>
    /// matching no row returns <see langword="false"/>, never throws.
    /// </summary>
    public async Task<bool> SetEligibleAsync(long mediaId, bool eligible, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(new CommandDefinition(
            "update library.media set eligible = @eligible where id = @mediaId",
            new { mediaId, eligible }, cancellationToken: ct));
        return affected == 1;
    }

    // ── Retired ad audio sweep (IAuthoredMediaSweep — gh-#3) ──────────────────────────────────────

    /// <summary>Bound on one <see cref="ListIneligibleAsync"/> page; a larger backlog drains over
    /// several sweeps.</summary>
    const int MaxSweepRows = 1000;

    /// <summary><see cref="IAuthoredMediaSweep.ListIneligibleAsync"/>. Authored inserts stamp
    /// <c>mtime</c> from the rendered file and leave <c>discovered_at</c> null, so <c>mtime</c> is the age.</summary>
    public async Task<IReadOnlyList<AuthoredMediaFile>> ListIneligibleAsync(
        long libraryId, DateTimeOffset modifiedBefore, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AuthoredMediaFile>(new CommandDefinition(
            """
            select id as Id, path as Path from library.media
            where library_id = @libraryId and eligible = false and mtime < @cutoff
            order by id
            limit @limit
            """,
            new { libraryId, cutoff = modifiedBefore.UtcDateTime, limit = MaxSweepRows }, cancellationToken: ct));
        return rows.ToList();
    }

    /// <summary><see cref="IAuthoredMediaSweep.DeleteIneligibleAsync"/> — the <c>eligible = false</c>
    /// guard makes a row re-enabled since the list read survive. Child rows cascade.</summary>
    public async Task<bool> DeleteIneligibleAsync(long mediaId, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(new CommandDefinition(
            "delete from library.media where id = @mediaId and eligible = false",
            new { mediaId }, cancellationToken: ct));
        return affected == 1;
    }

    // ── Re-enrichment scheduling (IAdminMediaReenrichment — Epic J, STORY-051) ─────────────────────

    /// <summary>
    /// Builds the SET-clause fragment for a re-enrichment sentinel reset from a <see cref="ReenrichFields"/>
    /// bit-field. Every column name is a compile-time constant; no user input is ever interpolated into
    /// the SQL string (no injection surface in the SET clause — fields is parsed to the enum before
    /// reaching this method).
    ///
    /// Per-flag column mapping (SPEC F20.10, F46.4):
    ///   Cue     — cue_in_sec, cue_out_sec, cue_analyzed_at → null; state unchanged.
    ///   Energy  — intro_energy, outro_energy, energy_analyzed_at → null; state unchanged.
    ///   Loudness — integrated_lufs, true_peak_dbtp, measurable → null; state = 'discovered'.
    ///   Tags    — tags_edited_at → null; state = 'discovered'.
    ///   Bpm     — bpm, bpm_analyzed_at → null; state unchanged.
    ///   Year    — year_lookup_at, year_lookup_missed_at → null ONLY; year itself is untouched;
    ///             state unchanged (SPEC F48.6). Both sentinels reset together — clearing only the
    ///             older "attempted" timestamp would leave the F76.2 miss stamp in place, and the
    ///             row would stay excluded from the very re-lookup this reset requests.
    /// When both Loudness and Tags are requested, <c>state = 'discovered'</c> appears once.
    /// </summary>
    static string BuildReenrichSetClauses(ReenrichFields fields)
    {
        var parts = new List<string>();

        if (fields.HasFlag(ReenrichFields.Cue))
        {
            parts.Add("cue_in_sec = null");
            parts.Add("cue_out_sec = null");
            parts.Add("cue_analyzed_at = null");
        }

        if (fields.HasFlag(ReenrichFields.Energy))
        {
            parts.Add("intro_energy = null");
            parts.Add("outro_energy = null");
            parts.Add("energy_analyzed_at = null");
        }

        if (fields.HasFlag(ReenrichFields.Loudness))
        {
            parts.Add("integrated_lufs = null");
            parts.Add("true_peak_dbtp = null");
            parts.Add("measurable = null");
        }

        if (fields.HasFlag(ReenrichFields.Tags))
        {
            parts.Add("tags_edited_at = null");
        }

        if (fields.HasFlag(ReenrichFields.Bpm))
        {
            parts.Add("bpm = null");
            parts.Add("bpm_analyzed_at = null");
        }

        if (fields.HasFlag(ReenrichFields.Year))
        {
            // Sentinels only (SPEC F48.6) — deliberately NOT "year = null" alongside them; a wrong
            // year's correction surface is the F18 PATCH, not a re-roll of this lookup.
            parts.Add("year_lookup_at = null");
            // year_lookup_missed_at is the F76.2 re-claim gate; resetting only the sibling above
            // would leave a miss-stamped row permanently excluded from the next backfill tick.
            parts.Add("year_lookup_missed_at = null");
        }

        // state = 'discovered' is added once regardless of whether Loudness, Tags, or both are set.
        if (ResetsState(fields))
            parts.Add("state = 'discovered'");

        return string.Join(", ", parts);
    }

    /// <summary>
    /// True when the reset drops the row to <c>state = 'discovered'</c> (Loudness and/or Tags).
    /// Those rows must be handed to the enrichment worker via <see cref="EnqueueForEnrichment"/> —
    /// the discovered path is channel-fed (scanner deltas + startup recovery only), so without an
    /// explicit enqueue the row sits out of rotation until the next restart. Cue/energy resets keep
    /// <c>state = 'ready'</c> and are reclaimed by the polling backfill predicates instead.
    /// </summary>
    static bool ResetsState(ReenrichFields fields) =>
        fields.HasFlag(ReenrichFields.Loudness) || fields.HasFlag(ReenrichFields.Tags);

    /// <summary>
    /// Best-effort, non-blocking hand-off to the enrichment worker. A full channel is not an error:
    /// the sentinel reset has already committed, and the startup recovery query
    /// (<see cref="ListPendingEnrichmentAsync"/>) re-drives any <c>discovered</c> row it missed.
    /// </summary>
    void EnqueueForEnrichment(long id)
    {
        if (!enrichQueue.Writer.TryWrite(id))
            logger.LogWarning(
                "Enrichment queue full; media {Id} stays 'discovered' and will be recovered on the next startup", id);
    }

    /// <summary>
    /// Sentinel-resets the columns selected by <paramref name="fields"/> on the row identified by
    /// <paramref name="id"/> in a single UPDATE. Reaches any existing row regardless of
    /// <paramref name="scope"/> (SPEC F43.3 — scope is a curation filter, not an access gate).
    /// The WHERE clause matches by id alone, so 0 rows affected means the id does not exist — the
    /// same IDOR-safe existence-first signal used by <see cref="UpdateCoreAsync"/>.
    /// </summary>
    public async Task<ReenrichResult> ScheduleAsync(
        string id,
        ReenrichFields fields,
        LibraryScope scope,
        CancellationToken ct)
    {
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowId))
            return ReenrichResult.NotFound;

        var setClause = BuildReenrichSetClauses(fields);
        var sql = $"""
            update library.media
            set {setClause}
            where id = @rowId
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { rowId },
            cancellationToken: ct));

        if (affected == 0)
            return ReenrichResult.NotFound;

        if (ResetsState(fields))
            EnqueueForEnrichment(rowId);
        events.Publish(new MediaMutated("reenrich", rowId, 1));
        return ReenrichResult.Scheduled;
    }

    /// <summary>
    /// Sentinel-resets the columns selected by <paramref name="fields"/> on every row matching
    /// <paramref name="filter"/> within <paramref name="scope"/> in a single UPDATE.
    /// Uses <see cref="BuildAdminWhere"/> so the WHERE predicate set is identical to
    /// <see cref="ListAdminAsync"/>. Scope-bound by <c>library_id = ANY(@libraryIds)</c> — always
    /// first. Empty scope → 0, no SQL issued (default-deny). All filter values are Npgsql parameters.
    /// </summary>
    public async Task<int> ScheduleBulkAsync(
        MediaQuery filter,
        ReenrichFields fields,
        LibraryScope scope,
        CancellationToken ct)
    {
        // Default-deny: no scope = no rows to update.
        if (scope.IsEmpty) return 0;

        var setClause = BuildReenrichSetClauses(fields);
        var (where, filterParams) = BuildAdminWhere(filter, scope);

        var sql = $"""
            update library.media
            set {setClause}
            where {where}
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);

        // Cue/energy-only resets keep state='ready'; the polling backfills reclaim them — a plain
        // count is enough. State-resetting fields need the affected ids back so each row can be
        // handed to the enrichment worker (see EnqueueForEnrichment).
        if (!ResetsState(fields))
        {
            var affected = await conn.ExecuteAsync(new CommandDefinition(sql, filterParams, cancellationToken: ct));
            if (affected > 0)
                events.Publish(new MediaMutated("reenrich-bulk", null, affected));
            return affected;
        }

        var ids = (await conn.QueryAsync<long>(new CommandDefinition(
            sql + "\nreturning id", filterParams, cancellationToken: ct))).AsList();

        foreach (var id in ids)
            EnqueueForEnrichment(id);

        if (ids.Count > 0)
            events.Publish(new MediaMutated("reenrich-bulk", null, ids.Count));
        return ids.Count;
    }
}
