// gh-#1172 — The stored talk snapshot's track carries the track's original release year.
//
// The writer reads it for the current track through IOriginalYearReader and hands it to the snapshot source. A throwing reader never
// fails the render. Real writer, real rule book, scripted model.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureTheSnapshotCarriesTheOriginalYear
{
    const string Line = "A gentle one for the road, and mind the step on the way out.";

    sealed class FixedReader(int? year) : IOriginalYearReader
    {
        public List<string> Asked { get; } = [];

        public Task<int?> ReadOriginalYearAsync(string mediaId, CancellationToken ct)
        {
            Asked.Add(mediaId);
            return Task.FromResult(year);
        }
    }

    sealed class ThrowingReader : IOriginalYearReader
    {
        public Task<int?> ReadOriginalYearAsync(string mediaId, CancellationToken ct) =>
            throw new InvalidOperationException("database down");
    }

    static async Task<TalkSnapshot> JudgedAsync(IOriginalYearReader? reader)
    {
        var judge = new ScriptedJudgingRule("probe", "Probe", _ => null);
        var harness = new RulesSpecHarness([Line], [judge], originalYearReader: reader);
        await harness.WriteAsync();
        return Assert.Single(judge.Judged);
    }

    // Given a reader that knows the current track's original year
    public sealed class ScenarioAReaderKnowsTheYear
    {
        [Fact]
        public async Task TheSnapshotsTrackCarriesIt()
        {
            var reader = new FixedReader(1971);

            var snapshot = await JudgedAsync(reader);

            Assert.Equal(1971, snapshot.Track?.OriginalYear);
            Assert.Equal(["m1"], reader.Asked);
        }
    }

    // Given a reader that throws
    public sealed class ScenarioTheReaderThrows
    {
        [Fact]
        public async Task TheLineStillRendersWithNoOriginalYear()
        {
            var snapshot = await JudgedAsync(new ThrowingReader());

            Assert.NotNull(snapshot.Track);
            Assert.Null(snapshot.Track.OriginalYear);
        }
    }

    // Given no reader at all
    public sealed class ScenarioNoReader
    {
        [Fact]
        public async Task TheOriginalYearIsNull()
        {
            var snapshot = await JudgedAsync(null);

            Assert.NotNull(snapshot.Track);
            Assert.Null(snapshot.Track.OriginalYear);
        }
    }
}
