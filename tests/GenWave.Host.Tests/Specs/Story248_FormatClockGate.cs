// STORY-240–249 — Acceptance gate: the format clock converges (Epic FC / SPEC F91-F95, PLAN T131).
//
// BDD specification — xUnit. T118-T130 (this epic) replaced the single Station:Persona:ActiveId
// switch with the weekly format-clock grid: the seed-and-delete migration (T118), the pure
// ScheduleResolver (T119), the two re-backed seams (T120), the persona delete FK-guard (T121), the
// schedule week API (T122), sign-off/sign-on handoffs (T123/T124), the spectator dj/upNext/
// artworkUrl fields (T125/T126), and the Roster/Fire/editor/Hire admin-ui passes (T127-T130). This
// gate re-affirms the epic's disclosure, zero-diff, upgrade, and route-table promises independently
// of any single task's own specs — the Story141/147/153/162/212/221/230 idiom: every fact below is
// a real, always-run, non-Skip assertion, entirely in-process (WebApplicationFactory/static
// analysis, no docker dependency) — Story230's own lesson (a live-stack-gated fact flakes the gate
// itself) applies with extra force here, since nothing in this epic needs a live Kokoro/Icecast/
// Liquidsoap connection to prove.
//
// PLAN T131's own dependency line ("depends-on: ... T124 (or its ruled drop)") is moot by the time
// this gate builds: T124 shipped (03914d6..fd83126's own history carries it), so this gate holds
// the FULL epic, not a droppable-handoffs shrunk one — no PLAN.md edit needed, just this note.

using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using GenWave.Abstractions.Playout;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Host.Api;
using GenWave.Orchestration;

namespace GenWave.Host.Tests.Specs;

/// <summary>Stamps every request's Connection.LocalPort so the SurfaceGate sees the simulated
/// listener (mirrors Story172/238's own SimulatedPortStartupFilter — file-scoped, so this file
/// needs its own copy).</summary>
file sealed class FormatClockGateStartupFilter(int port) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.LocalPort = port;
            return nextMiddleware(context);
        });
        next(app);
    };
}

/// <summary>
/// Minimal <see cref="WebApplicationFactory{TEntryPoint}"/> for this file's route-table facts
/// (mirrors Story221's own <c>PersonaVisibilityGateWebFactory</c>) — only <see cref="EndpointDataSource"/>
/// metadata is ever inspected and, for the public-listener facts, a simulated
/// <see cref="Microsoft.AspNetCore.Http.ConnectionInfo.LocalPort"/>; no request ever reaches a
/// controller action, so no <c>IScheduleStore</c>/<c>IMediaExplicitOverride</c> double is needed —
/// only the hosted-service/catalog/persona-accessor removals every gate factory in this suite shares.
/// </summary>
file sealed class FormatClockGateWebFactory(int? simulatedPublicPort = null) : WebApplicationFactory<Program>
{
    internal const int PublicPort = 8081;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
        builder.UseSetting("Admin:Password", "test-password-x7z");
        if (simulatedPublicPort is int port)
        {
            builder.UseSetting("Station:SpectatorMode", "true");
            builder.UseSetting("Spectator:PublicPort", port.ToString());
        }

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IMediaCatalog>();
            services.AddSingleton<IMediaCatalog>(new FakeMediaCatalog(ready: null));
            services.RemoveAll<IActivePersonaAccessor>();
            services.AddSingleton<IActivePersonaAccessor>(new FakeActivePersonaAccessor());
            if (simulatedPublicPort is int port)
                services.AddSingleton<IStartupFilter>(new FormatClockGateStartupFilter(port));
        });
    }
}

/// <summary>Fixed <see cref="IStationDefaultEnvelopeSource"/> double — envelope content is
/// irrelevant to this gate's persona-resolution fact; only <see cref="OnAirSnapshot.PersonaId"/> is
/// ever asserted on.</summary>
file sealed class FixedEnvelopeSource : IStationDefaultEnvelopeSource
{
    public SegmentEnvelope Current => SegmentEnvelope.StationDefault;
}

public static class FeatureFormatClockGate
{
    /// <summary>Repo root, resolved relative to the test assembly's build output (Story074/102/107/
    /// 141/147/153/162/212/221/230's convention).</summary>
    static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    static string Sha256Hex(string relativePath)
    {
        var bytes = File.ReadAllBytes(Path.Combine(RepoRoot, relativePath));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Every public Spectator-prefixed wire DTO in <c>GenWave.Host.Api</c> — the same
    /// by-prefix reflection discovery Story221/230 use, narrowed to actual serialized payload shapes
    /// by excluding controllers and marker attributes structurally (Story230's own idiom), so a
    /// brand-new controller/attribute never pollutes the census but a brand-new DTO (or field)
    /// always does.</summary>
    static IReadOnlyList<Type> SpectatorWireDtoTypes() =>
        typeof(SpectatorController).Assembly.GetTypes()
            .Where(type => type.IsPublic
                && type.Namespace == "GenWave.Host.Api"
                && type.Name.StartsWith("Spectator", StringComparison.Ordinal)
                && !typeof(ControllerBase).IsAssignableFrom(type)
                && !typeof(Attribute).IsAssignableFrom(type))
            .ToList();

    // ---------------------------------------------------------------------
    // PART 1 (F93.1-F93.5) — disclosure: exactly dj/upNext(startsAt,dj)/artworkUrl joined the
    // public surface this epic, nothing else.
    // ---------------------------------------------------------------------

    public static class ScenarioSpectatorDisclosureGainedExactlyThreeFields
    {
        /// <summary>
        /// The complete, ordinal-sorted "TypeName.PropertyName" census over every spectator wire DTO
        /// (Story230's own idiom and, as of that gate's own PLAN T125 amendment, already the
        /// post-epic shape) — this gate's OWN copy, independent of Story230's, per the house
        /// convention that every gate owns its pin rather than sharing one point of failure. Confirmed
        /// at this task's own build time to be byte-identical to Story230's PinnedFieldCensus: nothing
        /// on this surface moved since T125/T126 shipped — no drift found writing this gate.
        /// </summary>
        /// ⚠️ Amended PLAN T251 (SPEC F116.4, STORY-311, outside this file's own T118-T130 epic):
        /// `show` joins both on-air shapes and `upNext.show` (NAME ONLY — no <c>Tagline</c> member)
        /// joins upNext — same amendment Story183/Story230 carry; Flavor never appears here (F115.3).
        /// ⚠️ Amended PLAN T299 (SPEC F129.2, F67.5 extension, STORY-335, outside this file's own
        /// T118-T130 epic): `djAvatarUrl` joins both on-air shapes — same amendment Story183/Story230
        /// carry.
        static readonly string[] PinnedFieldCensus =
        [
            "SpectatorAbout.EngineStartedAt", // gh-#540
            "SpectatorAbout.License",
            "SpectatorAbout.ProjectUrl",
            "SpectatorAbout.RequestsEnabled",
            "SpectatorAbout.StartedAt",
            "SpectatorAbout.StationName",
            "SpectatorAbout.StreamUrl",
            "SpectatorAbout.Version",
            "SpectatorPatterNowPlaying.Dj",
            "SpectatorPatterNowPlaying.DjAvatarUrl",
            "SpectatorPatterNowPlaying.DurationMs",
            "SpectatorPatterNowPlaying.Kind",
            "SpectatorPatterNowPlaying.Listeners",
            "SpectatorPatterNowPlaying.Show",
            "SpectatorPatterNowPlaying.StartedAt",
            "SpectatorPatterNowPlaying.State",
            "SpectatorPatterNowPlaying.UpNext",
            "SpectatorPlayHistoryPatterEntry.AiredAt",
            "SpectatorPlayHistoryPatterEntry.Kind",
            "SpectatorPlayHistoryResponse.Entries",
            "SpectatorPlayHistoryTrackEntry.AiredAt",
            "SpectatorPlayHistoryTrackEntry.Artist",
            "SpectatorPlayHistoryTrackEntry.Kind",
            "SpectatorPlayHistoryTrackEntry.Title",
            "SpectatorRequestAccepted.Note",
            "SpectatorRequestAccepted.Status",
            // gh-#131 (genre predicate + form pickers): the request-options pick lists and the two
            // optional picker fields on the submission — genre-granularity disclosure only, blessed
            // in Story183's contract table alongside this census.
            "SpectatorRequestOptions.Genres",
            "SpectatorRequestOptions.Moods",
            "SpectatorRequestSubmission.Genre",
            "SpectatorRequestSubmission.Mood",
            "SpectatorRequestSubmission.Wish",
            // SPEC F116.4/F115.3, STORY-311, PLAN T251: the now-playing show identity — name +
            // tagline only, never Flavor (F115.3, the persona-soul precedent).
            "SpectatorShow.Name",
            "SpectatorShow.Tagline",
            "SpectatorStandbyNowPlaying.Listeners",
            "SpectatorStandbyNowPlaying.State",
            "SpectatorStats.Enriching",
            "SpectatorStats.Failed",
            "SpectatorStats.Ready",
            // SPEC F102.10a, STORY-266, PLAN T166: the switcher's theme-list read — resolved
            // active slug plus the catalog's slug/name pairs, blessed in Story183's contract
            // table alongside this census.
            "SpectatorThemeOption.Name",
            "SpectatorThemeOption.Slug",
            "SpectatorThemesResponse.Active",
            "SpectatorThemesResponse.Options",
            // SPEC F150.3, STORY-369, PLAN T366: the thumbs 202 body's fixed shape and the
            // request DTO it's bound from — both blessed in Story183's contract table alongside
            // this census.
            "SpectatorThumbAccepted.Note",
            "SpectatorThumbAccepted.Status",
            "SpectatorThumbSubmission.Airing",
            "SpectatorThumbSubmission.Direction",
            // SPEC F149.4/F150.4, STORY-369, PLAN T358: the current airing's opaque token — blessed
            // in Story183's contract table alongside this census.
            "SpectatorTrackNowPlaying.Airing",
            "SpectatorTrackNowPlaying.Artist",
            "SpectatorTrackNowPlaying.ArtworkUrl",
            "SpectatorTrackNowPlaying.Dj",
            "SpectatorTrackNowPlaying.DjAvatarUrl",
            "SpectatorTrackNowPlaying.DurationMs",
            "SpectatorTrackNowPlaying.Kind",
            "SpectatorTrackNowPlaying.Listeners",
            "SpectatorTrackNowPlaying.Show",
            "SpectatorTrackNowPlaying.StartedAt",
            "SpectatorTrackNowPlaying.State",
            "SpectatorTrackNowPlaying.Title",
            "SpectatorTrackNowPlaying.UpNext",
            "SpectatorUpNext.Dj",
            "SpectatorUpNext.Show",
            "SpectatorUpNext.StartsAt",
            // NAME ONLY (SPEC F116.4) — no Tagline member, unlike SpectatorShow above.
            "SpectatorUpNextShow.Name",
        ];

        [Fact]
        public static void TheFullSpectatorWireCensusIsExactlyThePinnedSet()
        {
            var actual = SpectatorWireDtoTypes()
                .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Select(property => $"{type.Name}.{property.Name}"))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            Assert.Equal(PinnedFieldCensus, actual);
        }

        [Fact]
        public static void NoSpectatorPayloadCarriesScheduleSegmentEnvelopeOrPersonaIdVocabulary()
        {
            var spectatorTypes = SpectatorWireDtoTypes();
            Assert.NotEmpty(spectatorTypes);

            var forbidden = new[] { "schedule", "segment", "envelope", "personaid", "boundary" };
            var offendingMembers = spectatorTypes
                .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Select(property => $"{type.Name}.{property.Name}"))
                .Where(name => forbidden.Any(term => name.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            Assert.Empty(offendingMembers);
        }
    }

    // ---------------------------------------------------------------------
    // PART 2 — zero-diff engine/compose re-pin (Story141/147/153/162/212/221/230's own convention)
    // ---------------------------------------------------------------------

    public static class ScenarioEngineAndComposeCarryZeroDiffFromMain
    {
        // v2.7.0 epoch (T93's F88.4 export fix) — the SAME two hashes every other gate in this suite
        // carries (Story153/212/221/230's own copies). Verified at this task's own build time:
        // `git diff origin/main...HEAD -- engine/ compose.yaml` is empty, and a direct sha256sum of
        // both files matches these constants byte-for-byte — T118-T130 (the grid migration, the
        // resolver, the two re-backed seams, the FK-guard, the schedule API, the handoff producer,
        // the spectator wiring, the Roster/Fire/editor/Hire admin-ui passes) never touched either
        // file. No re-pin needed; this is that confirmation, run as its own always-green fact rather
        // than only asserted in a comment.
        //
        // ComposeYamlSha256 re-pinned 2026-07-29 (gh-#241): the piper service moves off the
        // amd64-only artibex/piper-http digest onto the repo-built ./piper build context
        // (published multi-arch per release via the gh-#240 matrix). Same wire shape, env,
        // volume, and healthcheck contract — a piper-service-only edit, another intentional
        // edit from a LATER epic, not a regression of this epic's zero-diff promise.
        // EngineScriptSha256 unchanged — gh-#241 does not touch engine/genwave.liq.
        // BOTH hashes re-pinned 2026-08-17 (gh-#575 follow-up): liquidsoap v2.4.4->v2.4.5 pin
        // comments refreshed in compose.yaml + engine/genwave.liq (prose only, zero functional
        // bytes — the FROM bump itself lives in engine/Dockerfile, outside both pinned files).
        // Another intentional edit from a later epic, not a regression of the zero-diff promise.
        // EngineScriptSha256 re-pinned 2026-09-28 (PLAN T600, SPEC F213.4, STORY-488, gh-#879):
        // genwave.liq gains a read-only gw_tuning server.register command reporting
        // GW_XFADE_MIN/GW_XFADE_MAX/GW_SAFE_GAP_SECONDS — an intentional edit from a later
        // epic, not a regression of this gate's own zero-diff promise.
        const string EngineScriptSha256 = "acd4067e7633a795d7fb9b509d13f97cc5c0fa80b3afc3b469cd6a721c875b6e";
        // ComposeYamlSha256 re-pinned 2026-07-30 (gh-#276): kokoro mem_limit 3g->4g + comment
        // refresh — ops-only edit, no service/wire/volume change. Another intentional edit from
        // a later epic, not a regression of this epic's zero-diff promise.
        // ComposeYamlSha256 re-pinned 2026-08-02 (gh-#334): Library__EnrichmentConcurrency becomes
        // ${LIBRARY_ENRICHMENT_CONCURRENCY:-4} — same default on every existing box, now overridable.
        // A pinned box with the admin plane off sets Admin__Enabled=false, closing PUT /api/settings, so the hardcoded
        // value left the operator no lever at all while enrichment pinned all four cores of a Pi 5.
        // Config-indirection only — no service, wire, volume or healthcheck change. Another intentional
        // edit from a later epic, not a regression of this epic's zero-diff promise.
        // ComposeYamlSha256 re-pinned 2026-08-14 (PLAN T148, SPEC F99.2/F99.3, STORY-257): TTS
        // failover becomes opt-in — Tts__Fallback__Endpoint/Tts__Fallback__Voice no longer ship on
        // the api service (the shipped default now resolves an empty fallback chain), and the
        // piper service gains `profiles: ["fallback"]` (off by default; an operator opts in with
        // `--with fallback` plus a live PUT /api/settings). Another intentional edit from a later
        // epic, not a regression of this epic's zero-diff promise.
        // ComposeYamlSha256 re-pinned 2026-08-18 (PLAN T316, SPEC F136.2, STORY-343): api's
        // depends_on: kokoro gains `required: false` — the core `up` no longer blocks/fails on
        // an absent or not-yet-healthy kokoro (staged startup — launch.sh's pinned flow pulls
        // + brings up db/icecast/engine/api[/piper] first, scoped `--no-deps` so kokoro can't
        // ride along via depends_on membership; a second, UNSCOPED pull + `up -d
        // --remove-orphans` (no --no-recreate) then converges kokoro/ollama/ollama-init plus
        // every other profile-gated service). Same T85/T93 epoch-break-and-re-pin ritual; a
        // `depends_on`-only edit — no service, wire, volume or healthcheck change.
        // ComposeYamlSha256 re-pinned 2026-09-06 (PLAN T412, SPEC F166.1/F166.2, STORY-395): a
        // new `voices` named volume plus the `voice-seed` one-shot init service — api gains a
        // read-write mount at `/voices` (F164.5) and a `required: false` depends_on on
        // voice-seed; kokoro gains a read-only mount at its own flat scan dir plus a `required`
        // (default) depends_on on voice-seed, so a failing seed fails the whole `up` (fail-loud,
        // same T85/T93 ritual). Comment-only follow-up same task: api's mount notes it writes as
        // root (no `USER` in its Dockerfile) into the volume's root-owned directory, and
        // voice-seed's own comment notes it is not redundant with Docker's empty-volume
        // auto-populate (api mounts the volume first under launch.sh's staged startup, and
        // api's image has no `/voices` path to auto-populate from).
        // ComposeYamlSha256 re-pinned 2026-09-28 (PLAN T598, SPEC F213.1/F213.3, gh-#879): the
        // api's depends_on no longer carries an engine: service_healthy entry (the two now boot
        // in parallel) and the engine healthcheck gains start_period: 45s; the engine service's
        // own comment block was rewritten to state the truth post-change. EngineScriptSha256
        // unchanged — this task does not touch engine/genwave.liq.
        // ComposeYamlSha256 re-pinned 2026-10-26 (PLAN T645/T646, SPEC F216, STORY-517): the optional
        // tunnel service and its `tunnel` profile are removed, and the comments that described
        // them are reworded for a home station; T646 then drops the "ollama" mention from the
        // kokoro comment (comment-only). No other service's behaviour changed. EngineScriptSha256
        // unchanged — this task does not touch engine/genwave.liq.
        // ComposeYamlSha256 re-pinned 2026-12-04 (gh-#272 step 1): every service gains
        // `security_opt: no-new-privileges` + `cap_drop: [ALL]` (+ commented cap_add where needed).
        // No other behaviour changed. EngineScriptSha256 unchanged.
        const string ComposeYamlSha256  = "a39daded634ea76ad0204919ef436b7842a0bb8211725966deb313225734172b";

        [Fact]
        public static void EngineScriptByteMatchesMain()
        {
            Assert.Equal(EngineScriptSha256, Sha256Hex(Path.Combine("engine", "genwave.liq")));
        }

        [Fact]
        public static void ComposeYamlByteMatchesMain()
        {
            Assert.Equal(ComposeYamlSha256, Sha256Hex("compose.yaml"));
        }
    }

    // ---------------------------------------------------------------------
    // PART 3 (F91.6) — upgrade-inaudible: the resolver-side half of "sounds identical"
    // ---------------------------------------------------------------------

    public static class ScenarioUpgradeIsInaudible
    {
        // db/27's seed-and-delete migration itself is proven directly against a real Postgres
        // instance in GenWave.MediaLibrary.Tests/Specs/Story242_UpgradeChangesNothing.cs
        // (Category=Integration — needs docker; deliberately NOT re-run here, per this gate's own
        // no-live-stack rule). That suite's ScenarioSeedingFromActiveId proves the migration produces
        // EXACTLY seven all-day rows (day 0-6, minute 0-1440), all seven naming the SAME migrated
        // persona id, envelope fields left null. What it does NOT itself prove — it never touches
        // ScheduleResolver at all — is the OTHER half of "sounds identical": that shape, fed through
        // the REAL resolver, actually resolves to that same persona at every instant of the week, the
        // way a pre-migration Station:Persona:ActiveId read always did (unconditionally, at any
        // wall-clock time). That is a pure, in-process fact — no DB, no docker — proven here, closing
        // the loop between "the migration produces this shape" (Story242) and "this shape sounds
        // identical to the old switch" (this gate) without duplicating either half.

        static ScheduleWeekSnapshot SeededMigrationShape(long migratedPersonaId) =>
            new(Enumerable.Range(0, 7)
                .Select(day => new ScheduleSegment(
                    Id: day + 1, Day: (DayOfWeek)day, StartMinute: 0, EndMinute: 1440,
                    PersonaId: migratedPersonaId, Genres: null, EnergyMin: null, EnergyMax: null))
                .ToList());

        /// <summary>A real Sunday (so <c>AddDays(0..6)</c> lands on <see cref="DayOfWeek.Sunday"/>..
        /// <see cref="DayOfWeek.Saturday"/> in order, matching the seeded shape's own
        /// <c>(DayOfWeek)day</c> construction) at four times of day per day — 28 samples spanning the
        /// whole week.</summary>
        static IEnumerable<DateTimeOffset> SampledInstantsAcrossTheWeek()
        {
            var sunday = new DateTimeOffset(2026, 7, 26, 0, 0, 0, TimeSpan.Zero);
            foreach (var day in Enumerable.Range(0, 7))
                foreach (var minutesPastMidnight in new[] { 0, 375, 750, 1439 })
                    yield return sunday.AddDays(day).AddMinutes(minutesPastMidnight);
        }

        [Fact]
        public static void EveryInstantOfTheWeekResolvesToTheSameMigratedPersona()
        {
            const long migratedPersonaId = 7;
            var snapshot = SeededMigrationShape(migratedPersonaId);
            var envelopeSource = new FixedEnvelopeSource();

            Assert.All(SampledInstantsAcrossTheWeek(), instant =>
            {
                var resolver = new ScheduleResolver(new FakeTimeProvider(instant), envelopeSource, stationClock: null);

                var onAir = resolver.Resolve(snapshot);

                Assert.Equal(migratedPersonaId, onAir.PersonaId);
            });
        }
    }

    // ---------------------------------------------------------------------
    // PART 4 — the epic's new admin routes carry policies + AdminSurface, and stay off the public
    // listener
    // ---------------------------------------------------------------------

    public static class ScenarioNewAdminRoutesCarryPoliciesAndStayOffThePublicListener
    {
        /// <summary>
        /// (verb, route pattern raw text, expected named policy) for the schedule week API (T122,
        /// SPEC F91.8) and the explicit-classification override (T115, SPEC F95.3) — named
        /// explicitly, rather than left to Story163's blanket "has SOME policy" sweep, so a future
        /// regression that quietly loosens one of these to a lesser admin plane names the offending
        /// route rather than only failing a generic assertion.
        /// </summary>
        static readonly (string Verb, string Route, string ExpectedPolicy)[] NewAdminRoutes =
        [
            ("GET", "api/schedule", AuthorizationPolicies.Settings),
            ("PUT", "api/schedule", AuthorizationPolicies.Settings),
            ("PUT", "api/media/{id:long}/explicit", AuthorizationPolicies.Curation),
        ];

        [Fact]
        public static void EachNewRouteCarriesAdminSurfaceAndItsNamedPolicy()
        {
            using var factory = new FormatClockGateWebFactory();
            _ = factory.CreateClient(); // force host build

            var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
                .OfType<RouteEndpoint>()
                .ToList();

            Assert.All(NewAdminRoutes, route =>
            {
                var endpoint = endpoints.SingleOrDefault(candidate =>
                        string.Equals(candidate.RoutePattern.RawText, route.Route, StringComparison.Ordinal)
                        && (candidate.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(route.Verb) ?? false))
                    ?? throw new InvalidOperationException($"no endpoint found for {route.Verb} {route.Route}");

                Assert.NotNull(endpoint.Metadata.GetMetadata<AdminSurfaceAttribute>());

                var actualPolicy = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Select(authorizeData => authorizeData.Policy)
                    .SingleOrDefault(policy => !string.IsNullOrEmpty(policy));
                Assert.Equal(route.ExpectedPolicy, actualPolicy);
            });
        }

        [Theory]
        [InlineData("GET", "/api/schedule")]
        [InlineData("PUT", "/api/schedule")]
        [InlineData("PUT", "/api/media/1/explicit")]
        public static async Task RouteReturns404OnThePublicListener(string verb, string path)
        {
            await using var factory = new FormatClockGateWebFactory(FormatClockGateWebFactory.PublicPort);
            var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

            var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(verb), path));

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
