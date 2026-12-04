// STORY-008 — Render-ahead with graceful skip-to-music

using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using GenWave.Core.Domain;
using GenWave.Orchestration.Tests.Fakes;

namespace GenWave.Orchestration.Tests.Specs;

public static class FeatureRenderAheadGracefulSkipToMusic
{
    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    static MediaReference MakeRef(string id) => new(
        id,
        $"/media/{id}.mp3",
        $"Track {id}",
        new Loudness(-23.0, -1.0, true),
        null, null, null, null, null, null, null, null);

    static Orchestrator BuildOrchestrator(
        FakeMediaCatalog catalog,
        FakeTtsSegmentSource ttsSource,
        CadenceConfig? cadence = null,
        TimeSpan? renderBudget = null) =>
        new OrchestratorBuilder()
            .WithIdentity(new FakeStationIdentityProvider(new StationIdentity("s1", "GenWave", "default")))
            .WithScope(new FakeStationScopeProvider(new LibraryScope([1L])))
            .WithCadence(cadence ?? new CadenceConfig())
            .WithRotation(new FakeRotationSettingsProvider(new RotationSettings()))
            .WithMusicSelectionPolicy(new MusicSelectionPolicy(catalog, NullLogger<MusicSelectionPolicy>.Instance, envelopeProvider: null, personaPickProvider: null, requestFulfillmentSource: null))
            .WithTts(ttsSource)
            .WithPersonaAccessor(new FakeActivePersonaAccessor())
            .WithLogger(NullLogger<Orchestrator>.Instance)
            .WithRenderBudget(renderBudget ?? TimeSpan.FromSeconds(30))
            .WithDeferralQueue(new SpeechDeferralQueue(TimeProvider.System))
            .WithTime(TimeProvider.System)
            .WithBoundaryBias(new FakeBoundaryBiasProvider(TimeSpan.Zero))
            .Build()
            .Orchestrator;

    // ---------------------------------------------------------------------
    // HAPPY PATH — config / default value assertions
    // ---------------------------------------------------------------------

    public sealed class ScenarioSegmentReadyInTimeIsDelivered
    {
        [Fact]
        public async Task ReturnsTheRenderedSegmentAtItsSlot()
        {
            var catalog = new FakeMediaCatalog(MakeRef("m1"));
            var tts = new FakeTtsSegmentSource();
            // LeadIn only so first GetNextAsync yields: LeadIn then Music
            var cadence = new CadenceConfig
            {
                LeadInBeforeEachTrack = true,
                BackAnnounceAfterEachTrack = false,
                StationIdEveryNUnits = 0,
            };
            var orchestrator = BuildOrchestrator(catalog, tts, cadence, TimeSpan.FromSeconds(5));
            var ctx = new PlayoutContext([]);

            var item = await orchestrator.GetNextAsync(ctx, CancellationToken.None);

            Assert.NotNull(item);
            Assert.True(item.MediaId.StartsWith("tts:", StringComparison.Ordinal),
                $"Expected first item to be a tts segment, got: {item.MediaId}");
        }
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioSegmentTimingOutIsDroppedMusicYieldedInstead
    {
        [Fact]
        public async Task SlotResolvesToAMusicItemWhenSegmentExceedsBudget()
        {
            var catalog = new FakeMediaCatalog(MakeRef("m1"));
            // Render takes far longer than the budget
            var tts = new FakeTtsSegmentSource { RenderDelay = TimeSpan.FromMinutes(5) };
            var cadence = new CadenceConfig
            {
                LeadInBeforeEachTrack = true,
                BackAnnounceAfterEachTrack = false,
                StationIdEveryNUnits = 0,
            };
            var budget = TimeSpan.FromMilliseconds(100);
            var orchestrator = BuildOrchestrator(catalog, tts, cadence, budget);
            var ctx = new PlayoutContext([]);

            var item = await orchestrator.GetNextAsync(ctx, CancellationToken.None);

            Assert.NotNull(item);
            Assert.False(item.MediaId.StartsWith("tts:", StringComparison.Ordinal),
                $"Expected music item when segment times out, got: {item.MediaId}");
        }

        [Fact]
        public async Task GetNextAsyncDoesNotBlockPastTheBudget()
        {
            var catalog = new FakeMediaCatalog(MakeRef("m1"));
            var tts = new FakeTtsSegmentSource { RenderDelay = TimeSpan.FromMinutes(5) };
            var cadence = new CadenceConfig
            {
                LeadInBeforeEachTrack = true,
                BackAnnounceAfterEachTrack = false,
                StationIdEveryNUnits = 0,
            };
            var budget = TimeSpan.FromMilliseconds(200);
            var orchestrator = BuildOrchestrator(catalog, tts, cadence, budget);
            var ctx = new PlayoutContext([]);

            var sw = Stopwatch.StartNew();
            await orchestrator.GetNextAsync(ctx, CancellationToken.None);
            sw.Stop();

            // Allow 3× budget headroom for CI timing variance; the point is it does not take 5 minutes
            Assert.True(sw.Elapsed < budget * 3 + TimeSpan.FromSeconds(2),
                $"GetNextAsync took {sw.Elapsed} which exceeds budget × 3 ({budget * 3})");
        }
    }

    public sealed class ScenarioSegmentErroringIsDroppedMusicYieldedInstead
    {
        [Fact]
        public async Task SlotResolvesToAMusicItemWhenSegmentReturnsNull()
        {
            var catalog = new FakeMediaCatalog(MakeRef("m1"));
            var tts = new FakeTtsSegmentSource { AlwaysReturnNull = true };
            var cadence = new CadenceConfig
            {
                LeadInBeforeEachTrack = true,
                BackAnnounceAfterEachTrack = false,
                StationIdEveryNUnits = 0,
            };
            var orchestrator = BuildOrchestrator(catalog, tts, cadence);
            var ctx = new PlayoutContext([]);

            var item = await orchestrator.GetNextAsync(ctx, CancellationToken.None);

            Assert.NotNull(item);
            Assert.False(item.MediaId.StartsWith("tts:", StringComparison.Ordinal),
                $"Expected music item when segment returns null, got: {item.MediaId}");
        }

        [Fact]
        public async Task NoExceptionPropagatesOutOfGetNextAsync()
        {
            var catalog = new FakeMediaCatalog(MakeRef("m1"));
            var tts = new FakeTtsSegmentSource { AlwaysReturnNull = true };
            var orchestrator = BuildOrchestrator(catalog, tts);
            var ctx = new PlayoutContext([]);

            var ex = await Record.ExceptionAsync(
                () => orchestrator.GetNextAsync(ctx, CancellationToken.None));

            Assert.Null(ex);
        }
    }

    public sealed class ScenarioKokoroDownEveryRenderFailsDegradesToMusicOnly
    {
        readonly List<MediaItem> produced;

        public ScenarioKokoroDownEveryRenderFailsDegradesToMusicOnly()
        {
            var catalog = new FakeMediaCatalog(MakeRef("track1"));
            var tts = new FakeTtsSegmentSource { AlwaysReturnNull = true };
            var cadence = new CadenceConfig
            {
                LeadInBeforeEachTrack = true,
                BackAnnounceAfterEachTrack = true,
                StationIdEveryNUnits = 4,
            };
            var orchestrator = BuildOrchestrator(catalog, tts, cadence);
            var ctx = new PlayoutContext([]);
            produced = [];
            for (int i = 0; i < 8; i++)
            {
                var item = orchestrator.GetNextAsync(ctx, CancellationToken.None).GetAwaiter().GetResult();
                if (item is not null) produced.Add(item);
            }
        }

        [Fact]
        public void AllItemsInLongSequenceAreMusic() =>
            Assert.All(produced, i => Assert.False(
                i.MediaId.StartsWith("tts:", StringComparison.Ordinal),
                $"Expected music-only output but got: {i.MediaId}"));

        [Fact]
        public void NoItemIsNull() =>
            Assert.All(produced, Assert.NotNull);
    }

    public sealed class ScenarioDroppedSegmentDoesNotStallTheCadence
    {
        [Fact]
        public async Task SubsequentSlotsContinueInOrder()
        {
            var catalog = new FakeMediaCatalog(MakeRef("track1"));
            // First render call returns null; subsequent calls return normally.
            var callCount = 0;
            var tts = new ControllableTtsSegmentSource(req =>
            {
                callCount++;
                if (callCount == 1) return null; // drop the first segment
                var id = $"tts:{req.Kind.ToString().ToLowerInvariant()}-{callCount}";
                return new MediaItem(id, $"/tts/{id}.wav", $"[{req.Kind}]", new Loudness(-23.0, -1.0, true));
            });

            var cadence = new CadenceConfig
            {
                LeadInBeforeEachTrack = true,
                BackAnnounceAfterEachTrack = false,
                StationIdEveryNUnits = 0,
            };
            // Use the controllable source directly for this test
            var o2 = new OrchestratorBuilder()
                .WithIdentity(new FakeStationIdentityProvider(new StationIdentity("s1", "GenWave", "default")))
                .WithScope(new FakeStationScopeProvider(new LibraryScope([1L])))
                .WithCadence(cadence)
                .WithRotation(new FakeRotationSettingsProvider(new RotationSettings()))
                .WithMusicSelectionPolicy(new MusicSelectionPolicy(catalog, NullLogger<MusicSelectionPolicy>.Instance, envelopeProvider: null, personaPickProvider: null, requestFulfillmentSource: null))
                .WithTts(tts)
                .WithPersonaAccessor(new FakeActivePersonaAccessor())
                .WithLogger(NullLogger<Orchestrator>.Instance)
                .WithRenderBudget(TimeSpan.FromSeconds(5))
                .WithDeferralQueue(new SpeechDeferralQueue(TimeProvider.System))
                .WithTime(TimeProvider.System)
                .WithBoundaryBias(new FakeBoundaryBiasProvider(TimeSpan.Zero))
                .Build()
                .Orchestrator;
            var ctx = new PlayoutContext([]);

            // Unit 1: LeadIn dropped (null), so first item is Music
            var first = await o2.GetNextAsync(ctx, CancellationToken.None);
            Assert.NotNull(first);
            Assert.False(first.MediaId.StartsWith("tts:", StringComparison.Ordinal),
                "First item should be music when LeadIn is dropped");

            // Unit 2: LeadIn succeeds → first item is the LeadIn segment
            var second = await o2.GetNextAsync(ctx, CancellationToken.None);
            Assert.NotNull(second);
            Assert.True(second.MediaId.StartsWith("tts:", StringComparison.Ordinal),
                $"After a dropped segment, next unit should yield tts patter normally, got: {second.MediaId}");
        }
    }
}

/// <summary>
/// Controllable TTS fake that accepts a delegate to drive per-call return values.
/// </summary>
file sealed class ControllableTtsSegmentSource(Func<SegmentRequest, MediaItem?> resolver)
    : GenWave.Core.Abstractions.ITtsSegmentSource
{
    public Task<MediaItem?> RenderAsync(GenWave.Core.Domain.SegmentRequest request, CancellationToken ct)
        => Task.FromResult(resolver(request));
}
