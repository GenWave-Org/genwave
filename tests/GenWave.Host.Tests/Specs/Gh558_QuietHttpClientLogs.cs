using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

// gh-#558: every outbound request logged 4 info lines (start/end × logical/client handler), about 97% of
// the api's log. Request chatter stays at Warning, except one timed line per LLM / voice-engine call (Dean's ruling:
// those times explain late or skipped DJ breaks); the station's own info lines stay.
public static class FeatureQuietHttpClientLogs
{
    public sealed class ScenarioTheShippedLogLevels
    {
        [Theory]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.SpeechEngineClient.ClientHandler")]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.Default.ClientHandler")]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.IcecastListenerStatsSource.LogicalHandler")]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.Llm.ClientHandler")]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.KokoroHealthProbe.ClientHandler")]
        [InlineData("appsettings.Development.json", "System.Net.Http.HttpClient.Llm.ClientHandler")]
        public void RequestChatterIsSilentButItsWarningsStillShow(string overlay, string category)
        {
            var logger = LoggerFrom(overlay).CreateLogger(category);
            Assert.False(logger.IsEnabled(LogLevel.Information));
            Assert.True(logger.IsEnabled(LogLevel.Warning));
        }

        // LogicalHandler's "End processing HTTP request after N ms" is the only per-call time for these.
        [Theory]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.Llm.LogicalHandler")]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.SpeechEngineClient.LogicalHandler")]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.PiperTtsSynthesizer.LogicalHandler")]
        [InlineData("appsettings.json", "System.Net.Http.HttpClient.KokoroFallbackRenderer.LogicalHandler")]
        [InlineData("appsettings.Development.json", "System.Net.Http.HttpClient.Llm.LogicalHandler")]
        public void LlmAndVoiceCallsKeepTheirTiming(string overlay, string category) =>
            Assert.True(LoggerFrom(overlay).CreateLogger(category).IsEnabled(LogLevel.Information));

        [Theory]
        [InlineData("GenWave.Tts.TtsSegmentSource")]
        [InlineData("GenWave.Host.Playout.PlayoutFeederService")]
        public void TheStationsOwnInfoLinesStay(string category) =>
            Assert.True(LoggerFrom("appsettings.json").CreateLogger(category).IsEnabled(LogLevel.Information));

        // The host's own layering: appsettings.json, then the environment file on top.
        static ILoggerFactory LoggerFrom(string overlay)
        {
            var hostDir = Path.Combine(RepoRootLocator.Find(AppContext.BaseDirectory), "src", "GenWave.Host");
            var config = new ConfigurationBuilder()
                .AddJsonFile(Path.Combine(hostDir, "appsettings.json"))
                .AddJsonFile(Path.Combine(hostDir, overlay))
                .Build();
            return new ServiceCollection()
                .AddLogging(b => b.AddConfiguration(config.GetSection("Logging")).AddProvider(new AnyLevelProvider()))
                .BuildServiceProvider()
                .GetRequiredService<ILoggerFactory>();
        }

        sealed class AnyLevelProvider : ILoggerProvider
        {
            public ILogger CreateLogger(string categoryName) => new AnyLevel();
            public void Dispose() { }

            sealed class AnyLevel : ILogger
            {
                public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
                public bool IsEnabled(LogLevel logLevel) => true;
                public void Log<TState>(LogLevel l, EventId e, TState s, Exception? x, Func<TState, Exception?, string> f) { }
            }
        }
    }
}
