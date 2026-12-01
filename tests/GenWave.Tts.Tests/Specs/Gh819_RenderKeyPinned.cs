// gh-#819 — the TTS cache key is pinned byte for byte, so a tidy-up can never re-key the station's cache
//
// Both render arms (ambient and snapshot) write their clip under a file named by the cache key. The names below
// were captured from the code BEFORE the gh-#819 tidy-up; a change to either key formula, its term order, its
// separator or its hashing turns this red. A deliberate key change updates these literals in the same PR and says
// so, since it re-renders every cached clip on the station.

using GenWave.Core.Domain;
using GenWave.Tts.Tests.Fakes;

namespace GenWave.Tts.Tests.Specs;

public sealed class FeatureRenderKeyPinned : SegmentSourceFixture
{
    const string AmbientKey = "7DA24C1F915C79AA3A10A5815D19FFEFB0E16C5B203355C6FCDC824F229B4540";
    const string SnapshotKey = "E679A4FB8E42C6721029875C8B819B4084A1D2E174A594D5F4EBFB16C7D8BCF2";

    string[] written = [];

    public override async Task InitializeAsync()
    {
        var source = Source();
        var request = new SegmentRequest(SegmentKind.StationId, "af_heart", "GenWave", null, DateTimeOffset.UtcNow, "test-station");

        await source.RenderAsync(request, CancellationToken.None);
        await source.RenderAsync(
            request with
            {
                Speaker = new SpeakerSnapshot(
                    PersonaId: 7, PersonaName: "Probe", Voice: "af_heart", Pace: 1.0, Rules: [], Corrections: [], ContentHash: "hash-a"),
            },
            CancellationToken.None);

        written = Directory.GetFiles(CacheRoot, "*.wav", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .ToArray();
    }

    /// <summary>The ambient arm (no planned speaker) keys its clip exactly as it did before the tidy-up.</summary>
    [Fact]
    public void TheAmbientKeyIsUnchanged() => Assert.Contains(AmbientKey, written);

    /// <summary>The snapshot arm (a planned speaker) keys its clip exactly as it did before the tidy-up.</summary>
    [Fact]
    public void TheSnapshotKeyIsUnchanged() => Assert.Contains(SnapshotKey, written);

    /// <summary>The two arms never share a key.</summary>
    [Fact]
    public void TheTwoArmsWriteTwoFiles() => Assert.Equal(2, written.Length);
}
