// STORY-084 — Status endpoint: one cheap aggregate for the dashboard (WIRE, Epic Q / SPEC F28.6)
//
// BDD specification — xUnit. GET /api/status (cookie-auth) returns
//   { startedAt, catalog: { ready, enriching, failed, unavailable }, safeScope: { libraryIds, playable } }
// camelCase (F18.1), catalog counts + safeScope.playable from IMediaCatalog.GetStatusCountsAsync
// (one grouped query; playable repeats /internal/safe-track's ready+measurable+eligible predicate),
// SafeScope read through IOptionsMonitor (live PUT visible without an api restart — the P9
// stale-snapshot finding this endpoint must not repeat).
//
// In-process scenarios construct StatusController directly with FakeMediaCatalog + a mutable
// FakeOptionsMonitor<StationOptions> (mirrors Story056/Story079's pattern) — no live stack
// required. ScenarioDeployedEndpoint and ScenarioDenyByDefault drive the real HTTP pipeline via
// WebApplicationFactory<Program> (mirrors Story056's SafeTrackWebFactory / Story058's
// SettingsApiWebFactory) so routing, cookie auth, and the deny-by-default fallback policy are all
// exercised for real. The SQL correctness of GetStatusCountsAsync against a live Postgres and the
// true no-restart live-overlay round trip are Q12's acceptance-gate job (E10/W7/.../P9 pattern) —
// not repeated here.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using GenWave.Core;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Host.Api;
using GenWave.Host.Engine;
using GenWave.Host.Options;
using GenWave.Host.Tests.Fakes;
using GenWave.Host.Tests.Support;
using GenWave.Tts;

namespace GenWave.Host.Tests.Specs;

// ── In-process fakes ──────────────────────────────────────────────────────────

/// <summary>No dependency has ever been probed — every lookup returns null, same as a fresh boot.</summary>
file sealed class FakeDependencyHealth : IDependencyHealth
{
    public DependencyHealthVerdict? GetVerdict(string dependencyName) => null;
}

/// <summary>
/// Minimal <see cref="IOptionsMonitor{T}"/> that returns <see cref="CurrentValue"/> on every read.
/// Call <see cref="Update"/> between calls to simulate a live settings-overlay reload (AC3).
/// </summary>
file sealed class FakeOptionsMonitor<T> : IOptionsMonitor<T>
{
    T current;
    internal FakeOptionsMonitor(T initial) => current = initial;
    internal void Update(T value) => current = value;
    public T CurrentValue => current;
    public T Get(string? name) => current;
    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

/// <summary>
/// <see cref="WebApplicationFactory{TEntryPoint}"/> for the deployed-pipeline scenarios. Sets
/// <c>Admin:Password</c> so the deny-by-default fallback policy is active, removes hosted services
/// that would attempt real Liquidsoap/DB connections, and replaces <see cref="IMediaCatalog"/> with
/// a controllable fake — mirrors Story056's <c>SafeTrackWebFactory</c> exactly. Both settings are
/// injected per-instance via <c>ConfigureWebHost</c>'s <c>UseSetting</c> (colon-form keys), which
/// reaches <c>AddMediaLibrary</c>'s composition-time <c>GetConnectionString("Library")</c> read in
/// Program.cs (verified empirically) — no process environment variable is mutated, so no other test
/// class can race with it.
/// </summary>
file sealed class StatusApiWebFactory(IMediaCatalog catalog) : WebApplicationFactory<Program>
{
    internal const string Password = "test-password-x7z";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development config provides Station:Id/Name/Voice/Scope/SafeScope and Tts:Endpoint so
        // ValidateOnStart() is satisfied without injecting them manually (Station:SafeScope:LibraryIds
        // defaults to [1] there).
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
        builder.UseSetting("Admin:Password", Password);

        builder.ConfigureTestServices(services =>
        {
            // Remove ALL hosted services — no Liquidsoap or DB connections during this test.
            services.RemoveAll<IHostedService>();

            // Replace IMediaCatalog with the controllable fake (the real MediaRepository requires
            // a live Postgres and must not be resolved during this test).
            services.RemoveAll<IMediaCatalog>();
            services.AddSingleton(catalog);

            // PLAN T371 (SPEC F149.5) — StatusController now also resolves IMediaRotationSink; the
            // real MediaRotationRepository requires a live Postgres, same reason IMediaCatalog is
            // faked above.
            services.RemoveAll<IMediaRotationSink>();
            services.AddSingleton<IMediaRotationSink>(new FakeMediaRotationSink());

            // PLAN T377 (SPEC F153.9) — StatusController now also resolves IRotFindingStore; the
            // real RotFindingRepository requires a live Postgres, same reason IMediaRotationSink is
            // faked immediately above.
            services.RemoveAll<IRotFindingStore>();
            services.AddSingleton<IRotFindingStore>(new FakeRotFindingStore());

            // T9 (SPEC F34.8): StatusController resolves IActivePersonaAccessor. The real accessor
            // is OnAirPersonaAccessor (SPEC F91.5, PLAN T120 — Station:Persona:ActiveId this comment
            // used to name is retired), which resolves through CachingScheduleResolver/IScheduleStore
            // before ever touching IPersonaStore — so leaving it wired would have this test's request
            // hit a real Postgres query against Station's (unset in this test) connection string the
            // moment StatusController's action actually calls it. Replaced with the fake, same as
            // IMediaCatalog above.
            services.RemoveAll<IActivePersonaAccessor>();
            services.AddSingleton<IActivePersonaAccessor>(new FakeActivePersonaAccessor());
        });
    }
}

// ── Shared helpers ──────────────────────────────────────────────────────────

public static class FeatureStatusEndpoint
{
    static StationOptions BuildStationOptions(IList<long>? safeScope = null) => new()
    {
        Id    = "test-station",
        Name  = "Test Station",
        Voice = "en-us",
        Scope = new StationScopeOptions { LibraryIds = [1L] },
        SafeScope = new StationScopeOptions { LibraryIds = safeScope ?? [1L] },
    };

    // Takes the monitor as a parameter (rather than constructing and handing one back) because the
    // concrete FakeOptionsMonitor<T> is file-scoped: a file-scoped type cannot appear in a member
    // signature of this non-file-scoped class. Callers that need to simulate a live reload build
    // their own FakeOptionsMonitor<StationOptions> and call .Update on it directly (AC3).
    //
    // The llm aggregate itself (SPEC F34.8, STORY-125) is exercised in Story125_LlmStatus.cs — every
    // scenario here defaults to a disabled writer + no persona + no attempt, so the catalog/safeScope
    // assertions this file makes are unaffected by T9's addition.
    static StatusController BuildController(
        IMediaCatalog catalog,
        IOptionsMonitor<StationOptions> stationMonitor,
        DateTimeOffset? startedAt = null)
    {
        var llmOptions = new FakeOptionsMonitor<LlmOptions>(new LlmOptions());
        var statusHolder = new LlmCopyStatusHolder();

        // STORY-188's degradation aggregate rides the same StatusController.Get response — every
        // scenario here is unrelated to it (catalog/safeScope only), so an unpinned, never-failed
        // controller (Normal) is enough to leave those pre-existing assertions unaffected.
        var degradationController = new DegradationController(
            new FakeDependencyHealth(),
            statusHolder,
            llmOptions,
            new FakeOptionsMonitor<DegradationOptions>(new DegradationOptions()),
            TimeProvider.System,
            NullLogger<DegradationController>.Instance);

        // `voice` (SPEC F99.5, F100.3, PLAN T149) rides the same response — every scenario here is
        // unrelated to it, so an unprobed (null-verdict) reader is enough to leave the
        // catalog/safeScope assertions unaffected (mirrors degradationController immediately above).
        var voiceHealthReader = new VoiceHealthReader(
            TestVoiceEngines.Active(DependencyNames.Kokoro), new FakeDependencyHealth());

        return new(
            catalog,
            new FakeMediaRotationSink(),
            new FakeRotFindingStore(),
            new FakeStationScopeProvider(LibraryScope.None),
            stationMonitor,
            llmOptions,
            statusHolder,
            new LlmCallCauseCounters(TimeProvider.System),
            new FakeLlmContextWindow(),
            degradationController,
            voiceHealthReader,
            new FakeActivePersonaAccessor(),
            new ProcessStartTime(startedAt ?? new DateTimeOffset(2026, 7, 11, 9, 30, 0, TimeSpan.Zero)),
            new PluginStatusAccessor(),
            AppVersion.From("0.0.0-test"),
            new SchemaVersionStatus(),
            new EngineSettingsStatus(),
            new FakeRepeatNumbersReader(),
            new FakeCallbackRateReader(),
            new FakeStaleVoiceItemsReader(),
            new FakeTalkDroppedLateReader(),
            new FakeRepeatStockLineReader(),
            new FakeAdSpotStateCounter(),
            TimeProvider.System)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    /// <summary>Serializes an <see cref="OkObjectResult"/>'s value and parses it back as JSON — the
    /// same shape the wire would carry, without spinning up a full HTTP pipeline.</summary>
    static JsonElement AsJson(IActionResult result)
    {
        var ok = Assert.IsType<OkObjectResult>(result);
        return JsonDocument.Parse(JsonSerializer.Serialize(ok.Value)).RootElement;
    }

    static long[] LibraryIds(JsonElement safeScope) =>
        safeScope.GetProperty("libraryIds").EnumerateArray().Select(e => e.GetInt64()).ToArray();

    // ── HAPPY PATH ────────────────────────────────────────────────────────

    public sealed class ScenarioAggregateShape
    {
        [Fact]
        public async Task ResponseIsOk()
        {
            var controller = BuildController(
                new FakeMediaCatalog(ready: null), new FakeOptionsMonitor<StationOptions>(BuildStationOptions()));

            var result = await controller.Get(CancellationToken.None);

            Assert.IsType<OkObjectResult>(result);
        }

        [Fact]
        public async Task BodyCarriesStartedAt()
        {
            var startedAt = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
            var controller = BuildController(
                new FakeMediaCatalog(ready: null),
                new FakeOptionsMonitor<StationOptions>(BuildStationOptions()),
                startedAt);

            var result = await controller.Get(CancellationToken.None);

            Assert.Equal(startedAt, AsJson(result).GetProperty("startedAt").GetDateTimeOffset());
        }

        [Fact]
        public async Task CatalogCountsMatchTheRowsByState()
        {
            var counts = new CatalogStatusCounts(Ready: 5, Enriching: 3, Failed: 2, Unavailable: 1, Playable: 4);
            var controller = BuildController(
                new FakeMediaCatalog(ready: null, statusCounts: counts),
                new FakeOptionsMonitor<StationOptions>(BuildStationOptions()));

            var result = await controller.Get(CancellationToken.None);

            var body = AsJson(result).GetProperty("catalog");
            Assert.Equal(5, body.GetProperty("ready").GetInt32());
            Assert.Equal(3, body.GetProperty("enriching").GetInt32());
            Assert.Equal(2, body.GetProperty("failed").GetInt32());
            Assert.Equal(1, body.GetProperty("unavailable").GetInt32());
        }

        [Fact]
        public async Task PropertyNamesAreCamelCase()
        {
            var controller = BuildController(
                new FakeMediaCatalog(ready: null), new FakeOptionsMonitor<StationOptions>(BuildStationOptions()));

            var result = await controller.Get(CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(result);
            var json = JsonSerializer.Serialize(ok.Value);

            foreach (var key in new[]
                     {
                         "startedAt", "catalog", "ready", "enriching", "failed", "unavailable",
                         "safeScope", "libraryIds", "playable",
                     })
            {
                Assert.Contains($"\"{key}\":", json, StringComparison.Ordinal);
            }

            // Guard against a future PascalCase regression (F18.1) rather than just checking presence.
            Assert.DoesNotContain("\"StartedAt\":", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"SafeScope\":", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"LibraryIds\":", json, StringComparison.Ordinal);
        }
    }

    public sealed class ScenarioSafeScopePlayablePredicate
    {
        // Arrange: SafeScope libraries hold 2 ready+measurable+eligible rows and 1 ineligible row.
        // The predicate itself (ready + measurable + eligible) is enforced by MediaRepository's
        // grouped SQL, proven identical to GetRandomReadyAsync's WHERE clause by construction; this
        // spec proves the controller passes the count straight through and scopes the call to
        // SafeScope (not the rotation Scope).

        [Fact]
        public async Task PlayableCountsOnlySafeTrackSelectableRows()
        {
            var counts = new CatalogStatusCounts(Ready: 3, Enriching: 0, Failed: 0, Unavailable: 0, Playable: 2);
            var catalog = new FakeMediaCatalog(ready: null, statusCounts: counts);
            var controller = BuildController(
                catalog, new FakeOptionsMonitor<StationOptions>(BuildStationOptions(safeScope: [1L])));

            var result = await controller.Get(CancellationToken.None);

            Assert.Equal(2, AsJson(result).GetProperty("safeScope").GetProperty("playable").GetInt32());
            var scope = Assert.Single(catalog.StatusCountsCalls);
            Assert.Equal([1L], scope.LibraryIds.ToArray());
        }

        [Fact]
        public async Task LibraryIdsEchoTheEffectiveScope()
        {
            var catalog = new FakeMediaCatalog(ready: null);
            var controller = BuildController(
                catalog, new FakeOptionsMonitor<StationOptions>(BuildStationOptions(safeScope: [7L, 8L])));

            var result = await controller.Get(CancellationToken.None);

            Assert.Equal(
                new long[] { 7L, 8L },
                LibraryIds(AsJson(result).GetProperty("safeScope")));
        }
    }

    public sealed class ScenarioLiveScopeNotBootSnapshot
    {
        [Fact]
        public async Task SafeScopeReflectsThePostBootValue()
        {
            // Arrange: SafeScope starts at [1] — mirrors a PUT /api/settings edit (STORY-058)
            // landing between the two GETs, with no controller/api restart in between.
            var catalog = new FakeMediaCatalog(ready: null);
            var stationMonitor = new FakeOptionsMonitor<StationOptions>(BuildStationOptions(safeScope: [1L]));
            var controller = BuildController(catalog, stationMonitor);

            var first = await controller.Get(CancellationToken.None);
            Assert.Equal(new long[] { 1L }, LibraryIds(AsJson(first).GetProperty("safeScope")));

            stationMonitor.Update(BuildStationOptions(safeScope: [2L]));

            var second = await controller.Get(CancellationToken.None);
            Assert.Equal(new long[] { 2L }, LibraryIds(AsJson(second).GetProperty("safeScope")));

            Assert.Equal(2, catalog.StatusCountsCalls.Count);
            Assert.Equal([1L], catalog.StatusCountsCalls[0].LibraryIds.ToArray());
            Assert.Equal([2L], catalog.StatusCountsCalls[1].LibraryIds.ToArray());
        }
    }

    public sealed class ScenarioDeployedEndpoint
    {
        [Fact]
        public async Task RealRequestReturnsTheAggregate()
        {
            // Drives GET /api/status through the production HTTP pipeline (routing, cookie auth,
            // the deny-by-default fallback policy) with a valid cookie obtained via a real
            // POST /api/auth/login round trip.
            var counts = new CatalogStatusCounts(Ready: 5, Enriching: 3, Failed: 2, Unavailable: 1, Playable: 4);
            var catalog = new FakeMediaCatalog(ready: null, statusCounts: counts);
            await using var factory = new StatusApiWebFactory(catalog);
            var client = factory.CreateClient();

            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = StatusApiWebFactory.Password });
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

            var response = await client.GetAsync("/api/status");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

            Assert.True(body.TryGetProperty("startedAt", out _));

            var catalogJson = body.GetProperty("catalog");
            Assert.Equal(5, catalogJson.GetProperty("ready").GetInt32());
            Assert.Equal(3, catalogJson.GetProperty("enriching").GetInt32());
            Assert.Equal(2, catalogJson.GetProperty("failed").GetInt32());
            Assert.Equal(1, catalogJson.GetProperty("unavailable").GetInt32());

            var safeScopeJson = body.GetProperty("safeScope");
            Assert.Equal(4, safeScopeJson.GetProperty("playable").GetInt32());
            // appsettings.Development.json seeds Station:SafeScope:LibraryIds = [1].
            Assert.Equal(new long[] { 1L }, LibraryIds(safeScopeJson));
        }
    }

    // ── SAD PATH ──────────────────────────────────────────────────────────

    public sealed class ScenarioDenyByDefault
    {
        [Fact]
        public async Task MissingCookieIsUnauthorized()
        {
            var catalog = new FakeMediaCatalog(ready: null);
            await using var factory = new StatusApiWebFactory(catalog);
            var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

            var response = await client.GetAsync("/api/status");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}
