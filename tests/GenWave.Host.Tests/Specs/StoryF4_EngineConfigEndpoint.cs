// F4 (feature) — Wire station.settings → engine for GW_XFADE_*
//
// BDD specification — xUnit.
//
// GET /internal/engine-config returns a shell-sourceable text/plain body with the effective engine tuning
// keys (EngineTuningKeys.All) and GW_APP_VERSION last. "Effective" = the last configuration source wins,
// which is how a station.settings override beats the appsettings default.
//
// gh-#880: these facts drive the REAL endpoint through WebApplicationFactory. They used to test a private
// copy of the handler that had drifted (it still emitted two keys after F211 made it four).
//
// Operator-gated scenarios (genuinely require the running stack):
//   • Engine restart causes Liquidsoap to pick up the new xfade range from the overlay.
//   • Engine boots with api fallback (api unreachable → compose env defaults apply).

using GenWave.Host.Engine;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GenWave.Host.Tests.Specs;

public static class FeatureEngineConfigEndpoint
{
    const string OperatorGated =
        "manual: Operator-verified live (F4); see docs/PLAN.md Epic I follow-ups";

    /// <summary>Boots the host with <paramref name="values"/> as the last configuration source and reads the endpoint once.</summary>
    static async Task<string> GetEngineConfigAsync(params (string Key, string Value)[] values)
    {
        await using var factory = new EngineConfigWebFactory(values);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/internal/engine-config");
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadAsStringAsync();
    }

    static string[] LinesOf(string body) => body.TrimEnd('\n').Split('\n');

    // ── HAPPY PATH ────────────────────────────────────────────────────────

    public sealed class ScenarioDefaultValues : IAsyncLifetime
    {
        string body = "";

        public async Task InitializeAsync() =>
            body = await GetEngineConfigAsync(("GW_XFADE_MIN", "2"), ("GW_XFADE_MAX", "8"), ("GW_SAFE_GAP_SECONDS", "3"));

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ResponseContainsGwXfadeMinLine() => Assert.Contains("GW_XFADE_MIN=2", LinesOf(body));

        [Fact]
        public void ResponseContainsGwXfadeMaxLine() => Assert.Contains("GW_XFADE_MAX=8", LinesOf(body));

        [Fact]
        public void ResponseContainsGwSafeGapLine() => Assert.Contains("GW_SAFE_GAP_SECONDS=3", LinesOf(body));

        [Fact]
        public void ResponseIsOneLinePerTuningKeyThenTheVersion() =>
            Assert.Equal(
                [.. EngineTuningKeys.All, "GW_APP_VERSION"],
                LinesOf(body).Select(line => line[..line.IndexOf('=', StringComparison.Ordinal)]));

        [Fact]
        public void ResponseBodyIsShellSourceable()
        {
            // Each line must be KEY=VALUE with no spaces around '=' (POSIX shell assignment format).
            foreach (var line in LinesOf(body))
            {
                Assert.Matches(@"^[A-Z_]+=\S+$", line);
            }
        }
    }

    public sealed class ScenarioOverlayWinsOverDefault
    {
        [Fact]
        public async Task WhenBothKeysAreOverriddenBothOverrideValuesAppear()
        {
            // The overlay is the last source, so its values are what IConfiguration returns.
            var lines = LinesOf(await GetEngineConfigAsync(("GW_XFADE_MIN", "4"), ("GW_XFADE_MAX", "15")));

            Assert.Contains("GW_XFADE_MIN=4", lines);
            Assert.Contains("GW_XFADE_MAX=15", lines);
        }
    }

    public sealed class ScenarioSecretKeysNeverEmitted
    {
        [Fact]
        public async Task SecretKeysAreNeverIncludedInResponse()
        {
            // Secret keys exist in IConfiguration in production; the endpoint must not emit them.
            var body = await GetEngineConfigAsync(
                ("GW_XFADE_MIN", "2"),
                ("GW_XFADE_MAX", "8"),
                ("ICECAST_SOURCE_PASSWORD", "icepassword"),
                ("POSTGRES_PASSWORD", "pgpassword"));

            Assert.DoesNotContain(EngineConfigWebFactory.Password, body);
            Assert.DoesNotContain("Password", body);
            Assert.DoesNotContain("icepassword", body);
            Assert.DoesNotContain("pgpassword", body);
            Assert.DoesNotContain("Admin", body);
            Assert.DoesNotContain("ConnectionStrings", body);
            Assert.DoesNotContain("ICECAST_SOURCE", body);
            Assert.DoesNotContain("POSTGRES", body);
        }
    }

    // ── OPERATOR-GATED (live stack required — skip in CI) ─────────────────

    public sealed class ScenarioLiveStackVerification
    {
        [Fact(Skip = OperatorGated), Trait("Category", "Integration")]
        public void EngineConfigEndpointReturnsEffectiveXfadeValues()
        {
            // GET http://localhost:8080/internal/engine-config while the stack is running.
            // Verify the response is text/plain with one line per tuning key plus GW_APP_VERSION,
            // whose values match the current appsettings defaults (or a stored override if one was set).
            Assert.Fail(OperatorGated);
        }

        [Fact(Skip = OperatorGated), Trait("Category", "Integration")]
        public void AfterOverrideGwXfadeMaxEngineRestartUsesNewValue()
        {
            // 1. PUT /api/settings [{ key: GW_XFADE_MAX, value: "12" }] → 200.
            // 2. Verify /internal/engine-config returns GW_XFADE_MAX=12.
            // 3. Restart the engine container (docker compose restart engine).
            // 4. After restart, confirm crossfade transitions on the live stream are wider
            //    (audible; or measure via tools/smoke_test.sh CROSSFADE=12 window check).
            Assert.Fail(OperatorGated);
        }

        [Fact(Skip = OperatorGated), Trait("Category", "Integration")]
        public void EngineBootsWithFallbackWhenApiIsUnreachable()
        {
            // Stop the api container; start (or restart) the engine.
            // Verify engine boots successfully (Liquidsoap connects to Icecast and the
            // control socket port 1234 becomes available) using the compose GW_XFADE_* defaults.
            // Confirm the engine logs show the "api unreachable, using fallback" message.
            Assert.Fail(OperatorGated);
        }
    }
}

/// <summary>The real host with no background services, and the given values as the last configuration source.</summary>
file sealed class EngineConfigWebFactory((string Key, string Value)[] values) : WebApplicationFactory<Program>
{
    internal const string Password = "test-password-f4-engine-config";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
        builder.UseSetting("Admin:Password", Password);
        builder.ConfigureAppConfiguration(config =>
            config.AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(value.Key, value.Value))));
        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }
}
