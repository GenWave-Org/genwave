// gh-#1196 — Back-announces leave the next song to the intro, through the DJ-line flow
//
// Real writer, real rule book, scripted model: a back-announce whose first reply teases the next song is asked again, and the clean second reply airs.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureNextSongThroughTheFlow
{
    const string Teasing = "That was a good one. Next up, we're diving into The White Stripes with Seven Nation Army.";
    const string Clean = "That was a good one, a real keeper for the long way home.";

    public sealed class ScenarioABackAnnounceTeasesTheNextSong : IAsyncLifetime
    {
        RulesSpecHarness harness = null!;
        SegmentCopy copy = null!;

        public async Task InitializeAsync()
        {
            harness = new RulesSpecHarness([Teasing, Clean], [new NextSongRule()], kind: SegmentKind.BackAnnounce);
            copy = await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheFirstPromptCarriesTheNote() =>
            Assert.Contains("Don't say what plays next", harness.SystemPrompts[0] + "\n" + harness.UserPrompts[0], StringComparison.Ordinal);

        [Fact]
        public void TheTeaseIsAskedAgain() => Assert.Equal(2, harness.UserPrompts.Count);

        [Fact]
        public void TheCleanReplyAirs() => Assert.Contains("a real keeper for the long way home", copy.Text, StringComparison.Ordinal);
    }
}
