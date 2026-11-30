// gh-#726 — three integrity gaps in the ad job/approve path:
// 1. a write/preview claim checks the spot's state in the claim itself, so a racing approve/retire
//    between the controller's read and the stamp never gets a job stamped;
// 2. the job runner releases stamps a previous process left behind, as failed;
// 3. a promotion whose confirm fails deletes the moved file, unless the spot did land ready.

namespace GenWave.Ads.Tests.Specs;

using GenWave.Ads.Tests.Fakes;
using GenWave.Ads.Tests.Support;
using GenWave.Core.Domain;
using GenWave.Tts;
using Microsoft.Extensions.Configuration;

public static class Gh726FeatureAdJobIntegrity
{
    static AdSpotJobService BuildService(FakeAdSpotJobStore store)
    {
        var llmOptions = new FakeOptionsMonitor<LlmOptions>(new LlmOptions
        {
            Endpoint = "http://fake-llm.local", Model = "test-model", TimeoutSeconds = 5, MaxCopyChars = 300,
        });
        var recorder = new LlmCallRecorder(new LlmCallRing(llmOptions), new LlmCallCauseCounters(TimeProvider.System));
        var scriptWriter = new AdScriptWriter(
            new SingleHandlerHttpClientFactory(AdSpotWorkerHarness.ServeSameReplyEveryTime(AdSpotWorkerHarness.WellFormedReply)),
            llmOptions, recorder, new FakeDegradationModeReader(), new NoOpLogger<AdScriptWriter>(), TimeProvider.System);
        var adsOptions = new FakeOptionsMonitor<AdsOptions>(new AdsOptions());
        var stationIdentity = new FakeStationIdentityProvider(new StationIdentity("station-1", "Test Station", "station_voice"));
        var libraries = new FakeAdsLibraryStore();
        var renderService = new AdRenderService(
            new FakeCastSegmentAuthor(), store, new FakeAdminMediaLookup(), libraries, stationIdentity, AdTestVoices.SpeakersFor(stationIdentity),
            adsOptions, new AdSpotLocatorRoots("/media", "/authored"), new NoOpLogger<AdRenderService>());
        var stamper = new AdSpotStamper(store, new FakeAdBedPool(), libraries, adsOptions, new NoOpLogger<AdSpotStamper>());

        // The gate stays closed so an accepted job parks instead of running — these facts read the claim.
        return new AdSpotJobService(
            store, new FakeSponsorStore(_ => "Cravin's Diner"), scriptWriter, renderService, stamper, new FakePatterDurationEstimator(),
            new FakeAudiencePostureProvider(), new FakeOnAirRenderSignal { InFlight = true }, adsOptions, llmOptions,
            new ConfigurationBuilder().Build(), AdTestVoices.Kokoro, TimeProvider.System, new NoOpLogger<AdSpotJobService>());
    }

    static FakeAdSpotJobStore StoreWith(long id, AdState state)
    {
        var store = new FakeAdSpotJobStore();
        store.Seed(id, sponsorId: 1, "A brief.");
        store.Update(id, s => s with { State = state, Script = "ANNOUNCER: Hi." });
        return store;
    }

    public sealed class ScenarioAWriteOnASpotThatIsNoLongerADraft
    {
        [Theory]
        [InlineData(AdState.Approved)]
        [InlineData(AdState.Retired)]
        public async Task IsRefusedAndNothingIsStamped(AdState state)
        {
            var store = StoreWith(1, state);
            var service = BuildService(store);

            var result = await service.TryEnqueueAsync(1, "write", CancellationToken.None);

            Assert.Equal(AdSpotJobEnqueueResult.WrongState, result);
            Assert.Null((await store.GetByIdAsync(1, CancellationToken.None))!.JobKind);
        }

        [Fact]
        public async Task ADraftIsStillAccepted()
        {
            var service = BuildService(StoreWith(1, AdState.Draft));

            Assert.Equal(AdSpotJobEnqueueResult.Accepted, await service.TryEnqueueAsync(1, "write", CancellationToken.None));
        }
    }

    public sealed class ScenarioAPreviewOnASpotPastApproved
    {
        [Theory]
        [InlineData(AdState.Rendering)]
        [InlineData(AdState.Ready)]
        [InlineData(AdState.Retired)]
        public async Task IsRefusedAndNothingIsStamped(AdState state)
        {
            var store = StoreWith(1, state);
            var service = BuildService(store);

            Assert.Equal(AdSpotJobEnqueueResult.WrongState, await service.TryEnqueueAsync(1, "preview", CancellationToken.None));
            Assert.Null((await store.GetByIdAsync(1, CancellationToken.None))!.JobKind);
        }

        [Theory]
        [InlineData(AdState.Draft)]
        [InlineData(AdState.Approved)]
        public async Task DraftAndApprovedAreStillAccepted(AdState state)
        {
            var service = BuildService(StoreWith(1, state));

            Assert.Equal(AdSpotJobEnqueueResult.Accepted, await service.TryEnqueueAsync(1, "preview", CancellationToken.None));
        }
    }

    public sealed class ScenarioAJobStampLeftByAPreviousRun
    {
        [Fact]
        public async Task IsReleasedAsFailedWhenTheRunnerStarts()
        {
            var store = StoreWith(1, AdState.Draft);
            store.Update(1, s => s with { JobKind = "write", JobStartedAt = DateTime.UtcNow.AddMinutes(-5) });
            var service = BuildService(store);

            await service.StartAsync(CancellationToken.None);
            try
            {
                Assert.True(
                    await JobWait.TryWaitUntilAsync(() => store.ReleaseCalls.Count >= 1, TimeSpan.FromSeconds(5)),
                    "the runner never released left-over stamps");

                var spot = (await store.GetByIdAsync(1, CancellationToken.None))!;
                Assert.Null(spot.JobKind);
                Assert.Null(spot.JobStartedAt);
                Assert.Equal(AdSpotJobService.RestartedError, spot.JobError);
                Assert.Equal("write", spot.JobFailedKind);
            }
            finally
            {
                await service.StopAsync(CancellationToken.None);
            }
        }

        [Fact]
        public async Task AJobThisRunAcceptedIsNotReleased()
        {
            var store = StoreWith(1, AdState.Draft);
            var service = BuildService(store);
            Assert.Equal(AdSpotJobEnqueueResult.Accepted, await service.TryEnqueueAsync(1, "write", CancellationToken.None));

            await service.StartAsync(CancellationToken.None);
            try
            {
                Assert.True(await JobWait.TryWaitUntilAsync(() => store.ReleaseCalls.Count >= 1, TimeSpan.FromSeconds(5)));

                Assert.Contains(1L, store.ReleaseCalls[0]);
                Assert.Equal("write", (await store.GetByIdAsync(1, CancellationToken.None))!.JobKind);
            }
            finally
            {
                await service.StopAsync(CancellationToken.None);
            }
        }
    }

    public sealed class ScenarioAPromotionWhoseConfirmFails : IDisposable
    {
        static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        readonly string authoredRoot = Directory.CreateTempSubdirectory("gh726-promote-").FullName;
        readonly FakeAdSpotStore store = new() { MarkReadyResult = false };
        readonly FakeCastSegmentAuthor author = new()
        {
            LandResult = CastSegmentAuthorResult.Failure(CastSegmentFailureReason.ConfirmationFailed, "confirmation declined"),
        };

        public void Dispose() => Directory.Delete(authoredRoot, recursive: true);

        static AdSpot Spot(long id, string previewPath, AdState state = AdState.Rendering) => new(
            Id: id, SponsorId: 1, SponsorName: "Acme", Title: "Acme spot", Brief: null,
            Script: "ANNOUNCER: Hi.", Source: AdSource.Llm, PackSlug: null, SpotSeconds: 30,
            VoicePlan: null, BedMediaId: null, State: state, FailReason: null, MediaId: null,
            Generation: 1, CreatedAt: Now, StateChangedAt: Now, RenderedAt: null,
            RetiredAt: null, Version: "1",
            PreviewPath: previewPath, PreviewAt: Now, PreviewKey: "deadbeef");

        async Task<(AdPromotionOutcome Outcome, string Moved)> PromoteAsync()
        {
            var previewDir = Directory.CreateDirectory(Path.Combine(authoredRoot, "preview")).FullName;
            var previewPath = Path.Combine(previewDir, "7-deadbeef.wav");
            File.WriteAllBytes(previewPath, "RIFF"u8.ToArray());

            var libraries = new FakeAdsLibraryStore();
            libraries.AddExisting("ads");
            var stationIdentity = new FakeStationIdentityProvider(new StationIdentity("station-1", "Test Station", "station_voice"));
            var service = new AdRenderService(
                author, store, new FakeAdminMediaLookup(), libraries, stationIdentity, AdTestVoices.SpeakersFor(stationIdentity),
                new FakeOptionsMonitor<AdsOptions>(new AdsOptions { LibraryName = "ads" }),
                new AdSpotLocatorRoots("/media", authoredRoot), new NoOpLogger<AdRenderService>());

            var live = new AdLiveSettings(
                AnnouncerVoice: "", CastVoices: [], BedFadeMs: AdLiveSettingsReader.DefaultBedFadeMs,
                BedDuckDb: AdLiveSettingsReader.DefaultBedDuckDb, TargetLufs: AdLiveSettingsReader.DefaultTargetLufs,
                StationVoice: "", ActiveEngine: "kokoro");
            var outcome = await service.PromotePreviewAsync(Spot(7, previewPath), live, CancellationToken.None);
            return (outcome, author.LastLandAssembled!.Path);
        }

        [Fact]
        public async Task TheMovedFileIsDeleted()
        {
            var (outcome, moved) = await PromoteAsync();

            Assert.True(outcome is AdPromotionOutcome.Failed { FileMoved: true });
            Assert.False(File.Exists(moved), "the moved file was left under the ads root");
        }

        [Fact]
        public async Task TheFileIsKeptWhenTheSpotDidLandReady()
        {
            store.SpotOnReRead = Spot(7, "unused", AdState.Ready);

            var (_, moved) = await PromoteAsync();

            Assert.True(File.Exists(moved), "a ready spot's audio was deleted");
        }

        [Fact]
        public async Task TheFileIsKeptWhenTheReReadFails()
        {
            store.GetByIdThrows = new InvalidOperationException("db down");

            var (_, moved) = await PromoteAsync();

            Assert.True(File.Exists(moved), "the file was deleted without knowing the spot's state");
        }
    }
}
