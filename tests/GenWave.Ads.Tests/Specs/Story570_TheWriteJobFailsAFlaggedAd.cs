// STORY-570 — One flow for flagged talk, the write-job half (SPEC F220.14 · gh-#1047)
//
// Entry point: AdSpotJobService's "write" job with the real AdScriptWriter in rules mode, over a flow that reports the ad still flagged.

namespace GenWave.Ads.Tests.Specs;

using GenWave.Ads.Tests.Fakes;
using GenWave.Ads.Tests.Support;
using GenWave.Core.Domain;
using GenWave.Tts;
using Microsoft.Extensions.Configuration;

public static class FeatureFlaggedAdsFailTheWriteJob
{
    const string Reason = "the re-ask was flagged again (Alpha rule, Bravo rule)";

    // AC5 — a still-flagged write job ends with an error naming every flagged rule, never a silent clear
    public sealed class ScenarioAWriteJobIsStillFlagged
    {
        [Fact]
        public async Task TheJobErrorNamesEveryFlaggedRule()
        {
            const long spotId = 1;
            var store = new FakeAdSpotJobStore();
            store.Seed(spotId, sponsorId: 1, "A deal so good it's almost illegal.");
            var llmOptions = new FakeOptionsMonitor<LlmOptions>(new LlmOptions
            {
                Endpoint = "http://fake-llm.local", Model = "test-model", TimeoutSeconds = 5, MaxCopyChars = 300,
            });
            var recorder = new LlmCallRecorder(new LlmCallRing(llmOptions), new LlmCallCauseCounters(TimeProvider.System));
            var scriptWriter = new AdScriptWriter(
                new SingleHandlerHttpClientFactory(AdSpotWorkerHarness.ServeSameReplyEveryTime(AdSpotWorkerHarness.WellFormedReply)),
                llmOptions, recorder, new FakeDegradationModeReader(), new NoOpLogger<AdScriptWriter>(), TimeProvider.System,
                rulesFlow: new StillFlaggedAdRulesFlow(Reason));
            var adsOptions = new FakeOptionsMonitor<AdsOptions>(new AdsOptions());
            var stationIdentity = new FakeStationIdentityProvider(new StationIdentity("station-1", "Test Station", "station_voice"));
            var libraries = new FakeAdsLibraryStore();
            var renderService = new AdRenderService(
                new FakeCastSegmentAuthor(), store, new FakeAdminMediaLookup(), libraries, stationIdentity, AdTestVoices.SpeakersFor(stationIdentity),
                adsOptions, new AdSpotLocatorRoots("/media", "/authored"), new NoOpLogger<AdRenderService>());
            var stamper = new AdSpotStamper(store, new FakeAdBedPool(), libraries, adsOptions, new NoOpLogger<AdSpotStamper>());

            var service = new AdSpotJobService(
                store, new FakeSponsorStore(_ => "Cravin's Diner"), scriptWriter, renderService, stamper, new FakePatterDurationEstimator(),
                new FakeAudiencePostureProvider(), new FakeOnAirRenderSignal { InFlight = false }, adsOptions, llmOptions,
                new ConfigurationBuilder().Build(), AdTestVoices.Kokoro, TimeProvider.System, new NoOpLogger<AdSpotJobService>());

            await service.StartAsync(CancellationToken.None);
            try
            {
                Assert.Equal(AdSpotJobEnqueueResult.Accepted, await service.TryEnqueueAsync(spotId, "write", CancellationToken.None));
                Assert.True(
                    await JobWait.TryWaitUntilAsync(() => store.ClearJobCallCount(spotId) >= 1, TimeSpan.FromSeconds(5)),
                    "the write job never cleared");

                Assert.Equal(Reason, (await store.GetByIdAsync(spotId, CancellationToken.None))!.JobError);
            }
            finally
            {
                await service.StopAsync(CancellationToken.None);
                service.Dispose();
            }
        }
    }
}
