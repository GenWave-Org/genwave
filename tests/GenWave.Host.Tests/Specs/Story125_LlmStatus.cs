// STORY-125 — LLM health visible on the dashboard (WIRE, api half)
//
// BDD specification — xUnit. GET /api/status gains the llm aggregate from config + the
// in-memory last-attempt holder + the active-persona accessor. NO active health-polling: an idle
// station sends the LLM zero requests. ScenarioStatusAggregate constructs StatusController
// directly with fakes (mirrors Story084's own idiom — no live stack required).
// ScenarioNoActiveHealthPolling drives the REAL production DI graph through
// WebApplicationFactory<Program> (mirrors Story084's StatusApiWebFactory) with the real
// LlmCopyWriter/LlmOptions wired exactly as Program.cs registers them and Llm:Endpoint genuinely
// enabled — the strongest honest form available at this level: not "the controller's constructor
// happens to omit IHttpClientFactory" (true, but a static fact a future refactor could silently
// break) but a runtime count of IHttpClientFactory.CreateClient calls across N real polls, proven
// zero. The tile's UI half is jest (dashboard-llm-tile.spec.tsx).
//
// ScenarioDominantCause (SPEC F139.2, STORY-353, PLAN T334) covers the llm aggregate's three newer
// fields the same way — StatusController constructed directly with a caller-supplied
// LlmCallCauseCounters, no live stack required. The tile's UI half for THESE fields is jest
// (health-tile-llm-cause.spec.tsx).
//
// See docs/PLAN.md Epic T.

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

/// <summary>Minimal <see cref="IOptionsMonitor{T}"/> that returns <see cref="CurrentValue"/> on every read.</summary>
file sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;
    public T Get(string? name) => value;
    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

/// <summary>
/// <see cref="IHttpClientFactory"/> double that counts every <see cref="CreateClient"/> call — the
/// no-polling proof's instrument (ScenarioNoActiveHealthPolling): registered in place of the real
/// factory so a poll that ever dialed the LLM would show up here, with nothing else in the request
/// path (hosted services removed, IMediaCatalog/IActivePersonaAccessor faked) that could confound
/// the count.
/// </summary>
file sealed class CountingHttpClientFactory : IHttpClientFactory
{
    int createClientCallCount;

    public int CreateClientCallCount => createClientCallCount;

    public HttpClient CreateClient(string name)
    {
        Interlocked.Increment(ref createClientCallCount);
        return new HttpClient();
    }
}

/// <summary>
/// <see cref="WebApplicationFactory{TEntryPoint}"/> for the no-polling proof: brings up the REAL
/// production DI graph (Program.cs's own <c>LlmCopyWriter</c>/<c>LlmOptions</c> registrations,
/// untouched) with a genuinely enabled <c>Llm:Endpoint</c> — set via <c>ConfigureWebHost</c>'s
/// <c>UseSetting</c> (colon-form keys), which reaches <c>LlmOptions</c>' <c>ValidateOnStart()</c>
/// and every other composition-time config read in Program.cs (verified empirically), so no
/// process environment variable is mutated and no other test class can race with it.
/// <see cref="IMediaCatalog"/>/<see cref="IActivePersonaAccessor"/> are faked purely so this test
/// never needs a live Postgres — <see cref="IHttpClientFactory"/> is the ONE seam this scenario
/// actually cares about and is left real everywhere except itself.
/// </summary>
file sealed class LlmStatusWebFactory : WebApplicationFactory<Program>
{
    internal const string Password = "test-password-x7z";

    internal CountingHttpClientFactory HttpClientFactory { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development config provides Station:Id/Name/Voice/Scope/SafeScope and Tts:Endpoint so
        // ValidateOnStart() is satisfied without injecting them manually.
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
        builder.UseSetting("Admin:Password", Password);
        // Genuinely enabled (SPEC F34.2) — the negative this scenario proves is meaningful only if
        // the writer is actually wired to dial out, not merely disabled by an empty endpoint.
        builder.UseSetting("Llm:Endpoint", "https://llm.invalid/v1");
        builder.UseSetting("Llm:Model", "gpt-4o-mini");

        builder.ConfigureTestServices(services =>
        {
            // Remove ALL hosted services — no Liquidsoap or DB connections, and no orchestrator
            // tick that could otherwise render a segment (and legitimately dial the LLM) during
            // this test.
            services.RemoveAll<IHostedService>();

            // Replace IMediaCatalog with the controllable fake (the real MediaRepository requires
            // a live Postgres and must not be resolved during this test) — mirrors Story084's
            // StatusApiWebFactory.
            services.RemoveAll<IMediaCatalog>();
            services.AddSingleton<IMediaCatalog>(new FakeMediaCatalog(ready: null));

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

            // Replace IActivePersonaAccessor for the same reason: the real implementation's
            // IPersonaStore constructor dependency would otherwise force a Postgres data source to
            // build against Station's (unset here) connection string.
            services.RemoveAll<IActivePersonaAccessor>();
            services.AddSingleton<IActivePersonaAccessor>(new FakeActivePersonaAccessor());

            // The instrument: swap the real IHttpClientFactory for the counting stub. LlmCopyWriter
            // itself stays the real Program.cs registration — only its HTTP seam is replaced.
            services.RemoveAll<IHttpClientFactory>();
            services.AddSingleton<IHttpClientFactory>(HttpClientFactory);
        });
    }
}

// ── Shared helpers ──────────────────────────────────────────────────────────

public static class FeatureLlmStatus
{
    static StationOptions BuildStationOptions() => new()
    {
        Id    = "test-station",
        Name  = "Test Station",
        Voice = "en-us",
        Scope = new StationScopeOptions { LibraryIds = [1L] },
        SafeScope = new StationScopeOptions { LibraryIds = [1L] },
    };

    static StatusController BuildController(
        LlmOptions? llmOptions = null,
        LlmCopyStatusHolder? statusHolder = null,
        Persona? activePersona = null,
        LlmCallCauseCounters? causeCounters = null,
        ILlmContextWindow? llmContextWindow = null)
    {
        var resolvedLlmOptions = llmOptions ?? new LlmOptions();
        var resolvedStatusHolder = statusHolder ?? new LlmCopyStatusHolder();
        var llmOptionsMonitor = new FakeOptionsMonitor<LlmOptions>(resolvedLlmOptions);

        // STORY-188's degradation aggregate rides the same StatusController.Get response — this
        // suite's own scenarios only assert the pre-existing llm.* fields, so a controller with no
        // real dependency probes/failures (Normal, unpinned) is enough to keep those unaffected.
        var degradationController = new DegradationController(
            new FakeDependencyHealth(),
            resolvedStatusHolder,
            llmOptionsMonitor,
            new FakeOptionsMonitor<DegradationOptions>(new DegradationOptions()),
            TimeProvider.System,
            NullLogger<DegradationController>.Instance);

        // `voice` (SPEC F99.5, F100.3, PLAN T149) rides the same response — this suite's own
        // scenarios only assert the pre-existing llm.* fields, so an unprobed (null-verdict) reader
        // is enough to keep those unaffected (mirrors degradationController immediately above).
        var voiceHealthReader = new VoiceHealthReader(
            TestVoiceEngines.Active(DependencyNames.Kokoro), new FakeDependencyHealth());

        return new(
            new FakeMediaCatalog(ready: null),
            new FakeMediaRotationSink(),
            new FakeRotFindingStore(),
            new FakeStationScopeProvider(LibraryScope.None),
            new FakeOptionsMonitor<StationOptions>(BuildStationOptions()),
            llmOptionsMonitor,
            resolvedStatusHolder,
            causeCounters ?? new LlmCallCauseCounters(TimeProvider.System),
            llmContextWindow ?? new FakeLlmContextWindow(),
            degradationController,
            voiceHealthReader,
            new FakeActivePersonaAccessor { Persona = activePersona },
            new ProcessStartTime(new DateTimeOffset(2026, 7, 11, 9, 30, 0, TimeSpan.Zero)),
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

    // ---------------------------------------------------------------------
    // HAPPY PATH — the aggregate tells the truth
    // ---------------------------------------------------------------------

    public sealed class ScenarioStatusAggregate
    {
        [Fact]
        public async Task AWindowUnder8kReportsItsMemoryOffReason()
        {
            // SPEC F218.21: the cached context-window verdict rides llm.memoryOffReason (T699).
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "http://llm.test", Model = "m" },
                llmContextWindow: new FakeLlmContextWindow(4096, "context window 4096 < 8192, memory off"));

            var llm = AsJson(await controller.Get(CancellationToken.None)).GetProperty("llm");

            Assert.Equal("context window 4096 < 8192, memory off", llm.GetProperty("memoryOffReason").GetString());
        }

        [Fact]
        public async Task DisabledConfigReportsEnabledFalse()
        {
            // Llm:Endpoint "" → llm.enabled false, model/outcome null-ish (F34.8, AC1).
            var controller = BuildController(llmOptions: new LlmOptions { Endpoint = "", Model = "gpt-4o-mini" });

            var result = await controller.Get(CancellationToken.None);

            var llm = AsJson(result).GetProperty("llm");
            Assert.False(llm.GetProperty("enabled").GetBoolean());
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("model").ValueKind);
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("activePersona").ValueKind);
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("lastOutcome").ValueKind);
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("lastAttemptAt").ValueKind);
        }

        [Fact]
        public async Task EnabledConfigReportsModelAndActivePersona()
        {
            // llm.model == Llm:Model; llm.activePersona == accessor's name or null (F34.8, AC1).
            var now = DateTime.UtcNow;
            var persona = new Persona(3, "Neon Nightowl", "Spins vinyl til dawn.", "moody, late-night", "af_sky", now, now);
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "gpt-4o-mini" },
                activePersona: persona);

            var result = await controller.Get(CancellationToken.None);

            var llm = AsJson(result).GetProperty("llm");
            Assert.True(llm.GetProperty("enabled").GetBoolean());
            Assert.Equal("gpt-4o-mini", llm.GetProperty("model").GetString());
            Assert.Equal("Neon Nightowl", llm.GetProperty("activePersona").GetString());
        }

        [Fact]
        public async Task LastOutcomeAndTimestampComeFromTheStatusHolder()
        {
            // ok/failed + lastAttemptAt round-trip through the endpoint (F34.8, AC1).
            var holder = new LlmCopyStatusHolder();
            var attemptedAt = new DateTimeOffset(2026, 7, 12, 8, 0, 0, TimeSpan.Zero);
            holder.Record(LlmAttemptOutcome.Failed, attemptedAt);
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "gpt-4o-mini" },
                statusHolder: holder);

            var result = await controller.Get(CancellationToken.None);

            var llm = AsJson(result).GetProperty("llm");
            Assert.Equal("failed", llm.GetProperty("lastOutcome").GetString());
            Assert.Equal(attemptedAt, llm.GetProperty("lastAttemptAt").GetDateTimeOffset());
        }
    }

    // ---------------------------------------------------------------------
    // The F139.2 dominant-cause line (SPEC F139.2, STORY-353, PLAN T334) — StatusController's own
    // read of LlmCallCauseCounters.DominantFailure, riding this SAME response (no new poller).
    // ---------------------------------------------------------------------

    public sealed class ScenarioDominantCause
    {
        [Fact]
        public async Task NoFailuresRecordedLeavesTheDominantCauseFieldsNull()
        {
            // Given a fresh, unobserved counter store (nothing recorded at all)...
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "gpt-4o-mini" },
                causeCounters: new LlmCallCauseCounters(TimeProvider.System));

            var result = await controller.Get(CancellationToken.None);

            // Then all three fields are absent-as-null — nothing to explain a tile that isn't red.
            var llm = AsJson(result).GetProperty("llm");
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("dominantCause").ValueKind);
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("dominantCauseCount").ValueKind);
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("dominantCauseModel").ValueKind);
        }

        [Fact]
        public async Task RecordedFailuresNameTheHighestCountCauseAndItsModel()
        {
            // Given a mix of Copy-kind causes recorded within the rolling 24h window — Success is
            // the OUTRIGHT numeric majority (5, vs Timeout's 2 and OverLength's 1), so this fact
            // only discriminates a real Success-exclusion filter: deleting
            // `&& row.Cause != LlmCallCause.Success` from DominantFailure would make THIS fact
            // assert "success"/5, not "timeout"/2 — a same-count arrangement (review finding F1)
            // would pass either way and prove nothing about the filter at all.
            var counters = new LlmCallCauseCounters(TimeProvider.System);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Timeout, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Timeout, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.OverLength, "gemma3:12b", LlmCallKind.Copy);
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "gemma3:12b" },
                causeCounters: counters);

            var result = await controller.Get(CancellationToken.None);

            // Then the tile's own dominant-cause line names Timeout, its count, and the model it was
            // recorded against — Success is never a candidate (F139.2's own "why is the tile red")
            // even though it outnumbers every real failure.
            var llm = AsJson(result).GetProperty("llm");
            Assert.Equal("timeout", llm.GetProperty("dominantCause").GetString());
            Assert.Equal(2, llm.GetProperty("dominantCauseCount").GetInt32());
            Assert.Equal("gemma3:12b", llm.GetProperty("dominantCauseModel").GetString());
        }

        [Fact]
        public async Task AllSuccessLeavesTheDominantCauseFieldsNull()
        {
            // Given ONLY Success recorded, Copy kind, no failures at all — the backend half of the
            // "all three travel together" contract the admin-ui tile already pins on its own side
            // (health-tile-llm-cause.spec.tsx's "quiet states stay quiet" scenario).
            var counters = new LlmCallCauseCounters(TimeProvider.System);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Success, "gemma3:12b", LlmCallKind.Copy);
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "gemma3:12b" },
                causeCounters: counters);

            var result = await controller.Get(CancellationToken.None);

            // Then all three fields stay null — Success alone is nothing to explain.
            var llm = AsJson(result).GetProperty("llm");
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("dominantCause").ValueKind);
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("dominantCauseCount").ValueKind);
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("dominantCauseModel").ValueKind);
        }

        [Fact]
        public async Task TiedCountsBreakByCauseDeclarationOrder()
        {
            // Given Timeout and ConnectionFailure tied at 2 apiece, same model — LlmCallCause
            // declares Timeout before ConnectionFailure (SPEC F139.1's own enum order), so a
            // deterministic tie-break must always prefer Timeout, never whichever the underlying
            // dictionary happens to enumerate first (review finding F2).
            var counters = new LlmCallCauseCounters(TimeProvider.System);
            counters.Record(LlmCallCause.ConnectionFailure, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.ConnectionFailure, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Timeout, "gemma3:12b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Timeout, "gemma3:12b", LlmCallKind.Copy);
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "gemma3:12b" },
                causeCounters: counters);

            var result = await controller.Get(CancellationToken.None);

            var llm = AsJson(result).GetProperty("llm");
            Assert.Equal("timeout", llm.GetProperty("dominantCause").GetString());
        }

        [Fact]
        public async Task TiedCountsForTheSameCauseBreakByOrdinalModelName()
        {
            // Given the SAME cause tied at 2 apiece across two different models — the ordinally
            // FIRST model name wins ("model-a" < "model-b"), never whichever the dictionary
            // happens to enumerate first (review finding F2, same method one level down).
            var counters = new LlmCallCauseCounters(TimeProvider.System);
            counters.Record(LlmCallCause.Timeout, "model-b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Timeout, "model-b", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Timeout, "model-a", LlmCallKind.Copy);
            counters.Record(LlmCallCause.Timeout, "model-a", LlmCallKind.Copy);
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "model-a" },
                causeCounters: counters);

            var result = await controller.Get(CancellationToken.None);

            var llm = AsJson(result).GetProperty("llm");
            Assert.Equal("model-a", llm.GetProperty("dominantCauseModel").GetString());
        }

        [Fact]
        public async Task CrosstalkOnlyFailuresNeverNameTheCopyTileSDominantCause()
        {
            // Given a Crosstalk-kind failure only — the tile this endpoint's llm.* block feeds
            // reflects LlmCopyStatusHolder's own Copy-only verdict, never a banter miss...
            var counters = new LlmCallCauseCounters(TimeProvider.System);
            counters.Record(LlmCallCause.CanceledByWindow, "gemma3:12b", LlmCallKind.Crosstalk);
            var controller = BuildController(
                llmOptions: new LlmOptions { Endpoint = "https://llm.example/v1", Model = "gemma3:12b" },
                causeCounters: counters);

            var result = await controller.Get(CancellationToken.None);

            // Then the Copy-scoped dominant-cause fields stay null — a crosstalk-only cause never
            // leaks into a line that would misname why the COPY writer's own tile went red.
            var llm = AsJson(result).GetProperty("llm");
            Assert.Equal(JsonValueKind.Null, llm.GetProperty("dominantCause").ValueKind);
        }
    }

    // ---------------------------------------------------------------------
    // SAD PATH — status must never generate LLM traffic
    // ---------------------------------------------------------------------

    public sealed class ScenarioNoActiveHealthPolling
    {
        [Fact]
        public async Task RepeatedStatusPollsSendTheLlmZeroRequests()
        {
            // Mock request log stays empty across N polls with no renders (F34.8, AC3) — proven
            // here as zero IHttpClientFactory.CreateClient calls against the real production DI
            // graph, with Llm:Endpoint genuinely enabled.
            await using var factory = new LlmStatusWebFactory();
            var client = factory.CreateClient();

            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = LlmStatusWebFactory.Password });
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

            for (var i = 0; i < 5; i++)
            {
                var response = await client.GetAsync("/api/status");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, factory.HttpClientFactory.CreateClientCallCount);
        }
    }
}
