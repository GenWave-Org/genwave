// gh-#1061 — A cadence save changes the next break you hear: "every N units" counts units since the
// trigger last fired, not "the unit number is a multiple of N". Steady state is unchanged; turning a
// cadence on, or lowering N, lands on the next planned break instead of the next multiple of N.

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Orchestration.Tests.Fakes;

namespace GenWave.Orchestration.Tests.Specs;

public static class FeatureCadenceCountsSinceLast
{
    static List<int> FiredOrdinals(UnitCadence cadence, Func<int, int> everyNAt, int units)
    {
        var fired = new List<int>();
        for (var ordinal = 0; ordinal < units; ordinal++)
            if (cadence.TryFire(ordinal, everyNAt(ordinal)))
                fired.Add(ordinal);
        return fired;
    }

    public sealed class ScenarioTheRule
    {
        [Fact]
        public void SteadyStateFiresEveryNthUnitAndNeverUnitZero()
        {
            var fired = FiredOrdinals(new UnitCadence(), _ => 3, units: 10);

            Assert.Equal([3, 6, 9], fired);
        }

        [Fact]
        public void TurningItOnAfterAGapFiresOnTheNextUnit()
        {
            // Off for units 0–5, then N=4 from unit 6: the old modulo rule waited for unit 8.
            var fired = FiredOrdinals(new UnitCadence(), ordinal => ordinal < 6 ? 0 : 4, units: 11);

            Assert.Equal([6, 10], fired);
        }

        [Fact]
        public void LoweringNFiresOnTheNextUnit()
        {
            // N=10 for units 0–6, then N=4 from unit 7: the old modulo rule waited for unit 8.
            var fired = FiredOrdinals(new UnitCadence(), ordinal => ordinal < 7 ? 10 : 4, units: 12);

            Assert.Equal([7, 11], fired);
        }

        [Fact]
        public void TheSameUnitNeverFiresTwice()
        {
            var cadence = new UnitCadence();

            Assert.True(cadence.TryFire(2, 1));
            Assert.False(cadence.TryFire(2, 1));
        }
    }

    public sealed class ScenarioTheOrchestratorUsesIt
    {
        static MediaReference MakeRef(string id) => new(
            id, $"/media/{id}.mp3", $"Track {id}", new Loudness(-23.0, -1.0, true),
            null, null, null, null, null, null, null, null);

        // Pulls one whole unit: any segments, then its music track.
        static async Task<List<MediaItem>> PullUnitAsync(Orchestrator orchestrator)
        {
            var items = new List<MediaItem>();
            while (await orchestrator.GetNextAsync(new PlayoutContext([]), CancellationToken.None) is { } item)
            {
                items.Add(item);
                if (item.SegmentKind is null) break;
            }
            return items;
        }

        [Fact]
        public async Task TurningAdsOnAtFourAfterAGapAirsAnAdOnTheVeryNextUnit()
        {
            var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-05T00:00:00Z"));
            var adCadence = new FakeAdCadenceProvider(0);
            var vend = new FakeAdSpotVend
            {
                Answer = new MediaItem(
                    "spot-1", "/authored/ads/spot-1.wav", "Spot", new Loudness(-14.0, -1.0, true),
                    SegmentKind: SegmentKind.Ad),
            };
            var orchestrator = new OrchestratorBuilder()
                .WithPersonaAccessor(new FakeActivePersonaAccessor())
                .WithRenderBudget(TimeSpan.FromSeconds(30))
                .WithCatalog(new FakeMediaCatalog(MakeRef("track")))
                .WithDeferralQueue(new SpeechDeferralQueue(clock))
                .WithTime(clock)
                .WithLookahead(TimeSpan.Zero)
                .WithCadence(new CadenceConfig
                {
                    LeadInBeforeEachTrack = false,
                    BackAnnounceAfterEachTrack = false,
                    StationIdEveryNUnits = 0,
                })
                .WithTts(new FakeTtsSegmentSource())
                .WithLogger(NullLogger<Orchestrator>.Instance)
                .WithEvents(NoOpStationEventSink.Instance)
                .WithAdCadence(adCadence)
                .WithAdSpotVend(vend)
                .Build()
                .Orchestrator;

            for (var unit = 0; unit < 6; unit++) await PullUnitAsync(orchestrator); // units 0–5, ads off

            adCadence.EveryNUnits = 4;
            var next = await PullUnitAsync(orchestrator); // unit 6: 6 % 4 != 0, but 6 units since last

            Assert.Equal(SegmentKind.Ad, next[0].SegmentKind);
        }
    }
}
