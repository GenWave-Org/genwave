// STORY-575 AC7 — Opener history rides the snapshot (SPEC F220.33 · PLAN T811)
//
// BDD specification — xUnit. T811 activated every fact; the TalkOpener unit facts pin the shared opener helper.

using System.Text.Json.Nodes;
using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureOpenerInputsRoundTrip
{
    // AC7 — stored and read back
    public sealed class ScenarioASnapshotWithOpenerInputs
    {
        private static readonly TalkOpeners Openers =
            new(new TalkList<string>(["oh gang", "hey there"]), new TalkList<string>(["ah 2026", "so then"]), false);

        [Fact]
        public void TheInputsAreUnchanged()
        {
            var original = TalkSnapshots.DjLine("Oh gang, hello.") with { Openers = Openers };

            var back = TalkSnapshotJson.Deserialize(TalkSnapshotJson.Serialize(original));

            Assert.Equal(original, back);
            Assert.Equal(Openers, back.Openers);
        }

        [Fact]
        public void ASnapshotStoredWithoutThemReadsNull()
        {
            var json = JsonNode.Parse(TalkSnapshotJson.Serialize(TalkSnapshots.DjLine("Oh gang, hello.")))?.AsObject();
            Assert.NotNull(json);
            json.Remove("openers"); // a row stored before the field existed

            var back = TalkSnapshotJson.Deserialize(json.ToJsonString());

            Assert.Null(back.Openers);
        }
    }

    // F220.31 — the opener helper
    public sealed class ScenarioTheOpenerOfALine
    {
        [Theory]
        [InlineData("Oh, gang! Welcome back.", "oh gang")]
        [InlineData("Ah, 2026 is here.", "ah 2026")]
        [InlineData("  So... then   we go", "so then")]
        [InlineData("Well — okay then", "well okay")]
        public void ItIsTheFirstTwoWordsLowerCasedWithoutPunctuation(string line, string expected) =>
            Assert.Equal(expected, TalkOpener.Of(line));

        [Theory]
        [InlineData("Hello!")]
        [InlineData("")]
        [InlineData("  ...  ")]
        public void ALineOfFewerThanTwoWordsHasNone(string line) => Assert.Null(TalkOpener.Of(line));
    }
}
