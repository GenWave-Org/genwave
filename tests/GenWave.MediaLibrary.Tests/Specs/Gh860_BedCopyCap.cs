// gh-#860 — a bed clip too short to loop within MaxBedLoopCopies plays once instead of building a
// filter string past Linux's 128 KB single-argument limit. Pure facts on BuildBedFilterGraph, the
// Gh855_BedLoopJoinIsCrossfaded.cs idiom.

using GenWave.Core.Domain;
using GenWave.Loudness;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class Gh860FeatureBedCopyCap
{
    static string Graph(double cueOutSec, double totalSec) =>
        FfmpegAudioMixer.BuildBedFilterGraph(
            new AudioMixRequest("voice.wav", null, new AudioTags("station", "spot"), BedDuckDb: 0.0,
                BedPadSeconds: 0.0, OutputPath: "out.wav"),
            bedGainDb: 0.0, cueInSec: 0.0, cueOutSec: cueOutSec, totalDurationSec: totalSec, delayMs: 0);

    public sealed class ScenarioATinyClipUnderALongAd
    {
        // Given: the issue's case, a 0.05 s clip under a 60 s ad (~1,600 copies uncapped).
        readonly string graph = Graph(cueOutSec: 0.05, totalSec: 60.0);

        [Fact]
        public void PlaysTheClipOnceWithoutLooping() =>
            Assert.DoesNotContain("asplit", graph, StringComparison.Ordinal);

        [Fact]
        public void StaysFarUnderTheArgumentLimit() =>
            Assert.True(graph.Length < 4096, $"filter graph is {graph.Length} chars");
    }

    public sealed class ScenarioAClipRightAtTheCap
    {
        // Given: a clip short enough to need exactly MaxBedLoopCopies copies still loops, and its
        // filter string stays well under the 128 KB single-argument limit.
        // 60 s total; under 2 s the crossfade is seg/4, so copies = ceil((60 - 0.3125) / 0.9375) = 64 at
        // seg = 1.25 (1.24 s needs 65 and plays once).
        readonly string graph = Graph(cueOutSec: 1.25, totalSec: 60.0);

        [Fact]
        public void StillLoops() =>
            Assert.Contains($"asplit={FfmpegAudioMixer.MaxBedLoopCopies}", graph, StringComparison.Ordinal);

        [Fact]
        public void StaysUnderTheArgumentLimit() =>
            Assert.True(graph.Length < 128 * 1024 / 4, $"filter graph is {graph.Length} chars");
    }

    public sealed class ScenarioAZeroLengthCue
    {
        [Fact]
        public void PlaysOnceInsteadOfDividingByZero() =>
            Assert.DoesNotContain("asplit", Graph(cueOutSec: 0.0, totalSec: 30.0), StringComparison.Ordinal);
    }
}
