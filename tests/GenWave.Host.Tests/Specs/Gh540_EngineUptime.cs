// gh-#540 — both uptimes: the engine's own beside the app's, so a gap between them shows
//
// BDD specification — xUnit. The reply format is Liquidsoap 2.4's `uptime` telnet command,
// captured live from the dev station ("1d 23h 42m 24s"). The endpoint facts swap the reader for
// a fake; no spec here reaches an engine.

using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using GenWave.Core.Abstractions;
using GenWave.Host.Api;
using GenWave.Host.Engine;

namespace GenWave.Host.Tests.Specs;

file sealed class FixedEngineUptime(TimeSpan? uptime) : IEngineUptimeReader
{
    public Task<TimeSpan?> ReadAsync(CancellationToken ct) => Task.FromResult(uptime);
}

file sealed class EngineUptimeWebFactory(TimeSpan? uptime) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Station:SpectatorMode", "true");
        builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
        builder.UseSetting("Admin:Password", "test-password-x7z");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IMediaCatalog>();
            services.AddSingleton<IMediaCatalog>(new FakeMediaCatalog(ready: null));
            services.RemoveAll<IActivePersonaAccessor>();
            services.AddSingleton<IActivePersonaAccessor>(new FakeActivePersonaAccessor());
            services.RemoveAll<IEngineUptimeReader>();
            services.AddSingleton<IEngineUptimeReader>(new FixedEngineUptime(uptime));
        });
    }
}

public static class FeatureEngineUptime
{
    public sealed class ScenarioTheEngineReplyParses
    {
        [Theory]
        [InlineData("1d 23h 42m 24s\r\nEND\r\n", 1, 23, 42, 24)]
        [InlineData("0d 00h 00m 05s", 0, 0, 0, 5)]
        [InlineData("120d 01h 02m 03s\nEND", 120, 1, 2, 3)]
        public void TheDaysHoursMinutesSecondsReplyIsATimeSpan(string reply, int d, int h, int m, int s) =>
            Assert.Equal(new TimeSpan(d, h, m, s), LiquidsoapUptimeReader.Parse(reply));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("ERROR: unknown command")]
        [InlineData("5s")]
        public void AnythingElseIsUnknown(string? reply) => Assert.Null(LiquidsoapUptimeReader.Parse(reply));
    }

    public sealed class ScenarioSpectatorAboutCarriesTheEngineStart
    {
        static async Task<JsonElement> FetchAsync(WebApplicationFactory<Program> factory)
        {
            var response = await factory.CreateClient().GetAsync("/spectator/api/about");
            Assert.True(response.IsSuccessStatusCode, $"/spectator/api/about returned {(int)response.StatusCode}.");
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        }

        [Fact]
        public async Task EngineStartedAtIsNowMinusTheEngineUptime()
        {
            // Given an engine up for two hours
            await using var factory = new EngineUptimeWebFactory(TimeSpan.FromHours(2));

            // When the public about panel is fetched
            var before = DateTimeOffset.UtcNow;
            var body = await FetchAsync(factory);
            var after = DateTimeOffset.UtcNow;

            // Then engineStartedAt is two hours back (whole seconds), beside the app's own startedAt
            var engineStartedAt = body.GetProperty("engineStartedAt").GetDateTimeOffset();
            Assert.InRange(engineStartedAt, before.AddHours(-2).AddSeconds(-1), after.AddHours(-2));
            Assert.Equal(0, engineStartedAt.Millisecond);
            Assert.True(body.TryGetProperty("startedAt", out _));
        }

        [Fact]
        public async Task AnUnreadableEngineIsNullNeverAMadeUpTime()
        {
            await using var factory = new EngineUptimeWebFactory(null);
            var body = await FetchAsync(factory);
            Assert.Equal(JsonValueKind.Null, body.GetProperty("engineStartedAt").ValueKind);
        }
    }
}
