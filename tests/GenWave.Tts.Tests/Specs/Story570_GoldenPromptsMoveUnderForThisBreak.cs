// STORY-570 — One flow for flagged talk (SPEC F220 · PLAN F220)
//
// AC7 · F220.21 · T796, T797, T798. Persona sections whose lines all moved under "For this break". The golden prompts
// themselves (Golden/, STORY-567) are captured from the rules-form writer.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureGoldenPromptsMoveUnderForThisBreak
{
    // A card with quirks has a persona section even when every line of it moved under "For this break" (gh-#152)
    public sealed class ScenarioAPersonaWithQuirksButNoSoulMemoryOrName : IAsyncLifetime
    {
        const string Note = "Quirks: says \"stay golden\"";
        string system = "";

        public Task InitializeAsync()
        {
            var card = new PersonaCard(
                PersonaCard.CurrentSchemaVersion, "Flip", "", "", ["says \"stay golden\""], new VoiceSpec("kokoro", "af_heart", 1.0, "en"), 0, [], []);
            var now = new DateTimeOffset(2026, 11, 23, 18, 30, 0, TimeSpan.FromHours(-6));
            var request = new SegmentRequest(
                SegmentKind.LeadIn, "af_heart", "GenWave", new MediaItem("m1", "/media/x.mp3", "Astral Plane", new Loudness(-14.0, -1.0, true), "Valerie June"), now, "gw");
            var shaping = new TalkShaping(new TalkList<string>([Note]), TalkMemos.Empty, TalkList<string>.Empty);
            system = BreakPromptComposer.Compose(new BreakPromptInputs(
                request, null, card, false, null, [], 450, now, [])
            {
                Shaping = shaping,
            }).System;
            return Task.CompletedTask;
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ThePersonaOpeningIsUsed() =>
            Assert.StartsWith("You are a radio DJ writing live station patter - write every word in the voice", system, StringComparison.Ordinal);

        [Fact]
        public void ForThisBreakFollowsTheScaffoldWithTheQuirksNote() =>
            Assert.EndsWith("\n\n" + TalkShaping.ForThisBreakHeading + "\n" + Note, system, StringComparison.Ordinal);
    }

    // A shaper note never creates the persona section (F220.10): no soul and no quirks stays neutral
    public sealed class ScenarioAPersonaWithNoSoulAndNoQuirks : IAsyncLifetime
    {
        const string Note = "Said lately, skip this break: \"stay golden\"";
        string[] lines = [];

        public Task InitializeAsync()
        {
            var card = new PersonaCard(
                PersonaCard.CurrentSchemaVersion, "Flip", "", "", [], new VoiceSpec("kokoro", "af_heart", 1.0, "en"), 0, [], []);
            var now = new DateTimeOffset(2026, 11, 23, 18, 30, 0, TimeSpan.FromHours(-6));
            var request = new SegmentRequest(
                SegmentKind.LeadIn, "af_heart", "GenWave", new MediaItem("m1", "/media/x.mp3", "Astral Plane", new Loudness(-14.0, -1.0, true), "Valerie June"), now, "gw");
            var shaping = new TalkShaping(new TalkList<string>([Note]), TalkMemos.Empty, TalkList<string>.Empty);
            lines = BreakPromptComposer.Compose(new BreakPromptInputs(
                request, null, card, true, null, [], 450, now, [])
            {
                Shaping = shaping,
                Memory = new MemoryPacket(["Daisy the dog"]),
            }).System.Split('\n');
            return Task.CompletedTask;
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ThereIsNoNameLineAndNoNeverMentionList() =>
            Assert.Equal(
                0,
                lines.Count(l => l == LlmPromptBuilder.NeverMentionHeading || l.Contains("Flip", StringComparison.Ordinal)));

        [Fact]
        public void TheNoteStillAppearsUnderForThisBreak() =>
            Assert.Equal([TalkShaping.ForThisBreakHeading, Note], lines.SkipWhile(l => l != TalkShaping.ForThisBreakHeading).ToArray());

        [Fact]
        public void TheOpeningStaysNeutral() =>
            Assert.StartsWith("You are a personality-neutral radio DJ", lines[0], StringComparison.Ordinal);
    }
}
