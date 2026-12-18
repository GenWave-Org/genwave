// STORY-585 — Recent lines without sign-ins (SPEC F222.5 · PLAN T837)
//
// BDD specification — xUnit. The DJ's recent-lines prompt block shows each line with its sign-in left out; the judges still see whole lines.

using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.TalkRules.Tests.Fixtures;
using GenWave.Tts;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureRecentLinesWithoutSignIns
{
    private static readonly string[] Usual = ["alright genwave"];

    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.FromHours(-6));

    // F222.5 — the pure function
    public sealed class ScenarioSignInsAreLeftOut
    {
        [Fact]
        public void ASentenceWithTheWholeNameGoes() =>
            Assert.Equal("Alright, GenWave! That was a good one.", SignInSpacing.WithoutSignIn("Alright, GenWave! Captain Flip here. That was a good one.", "Captain Flip", []));

        [Fact]
        public void AShortFirstSentenceWithAUsualOpenerGoes() =>
            Assert.Equal("That was a good one.", SignInSpacing.WithoutSignIn("Alright, GenWave! That was a good one.", "Captain Flip", Usual));

        [Fact]
        public void TheNameSentenceAndTheOpenerSentenceBothGo() =>
            Assert.Equal("That was a good one.", SignInSpacing.WithoutSignIn("Alright, GenWave! Captain Flip here. That was a good one.", "Captain Flip", Usual));

        [Fact]
        public void ASpacedDashIsNotAWordWhenCountingTheOpenerSentence() =>
            Assert.Equal("Next up is a classic.", SignInSpacing.WithoutSignIn("Alright GenWave — good to be back. Next up is a classic.", "Captain Flip", Usual));

        [Fact]
        public void ANameInTheMiddleOfALongSentenceDropsTheWholeSentence() =>
            Assert.Equal("Next up is a classic.", SignInSpacing.WithoutSignIn("Well this is Captain Flip with the morning show for you. Next up is a classic.", "Captain Flip", []));
    }

    // F222.5 — what stays
    public sealed class ScenarioWhatIsKept
    {
        [Fact]
        public void ALongFirstSentenceWithAUsualOpenerLosesJustTheOpenerWords() =>
            Assert.Equal(
                "What a long and lovely morning it has been so far. Next up is a classic.",
                SignInSpacing.WithoutSignIn("Alright, GenWave, what a long and lovely morning it has been so far. Next up is a classic.", "Captain Flip", Usual));

        [Fact]
        public void TheLongSentenceKeepsItsOwnPunctuationAfterTheOpener() =>
            Assert.Equal(
                "Friday's been a lazy breeze through the tall pines.",
                SignInSpacing.WithoutSignIn("Howdy GenWave, Friday's been a lazy breeze through the tall pines.", "Captain Flip", ["howdy genwave"]));

        [Fact]
        public void WhatIsLeftStartsWithACapital() =>
            Assert.Equal(
                "Buckle up, folks, this one rolls on for a good long while.",
                SignInSpacing.WithoutSignIn("Alright GenWave -- buckle up, folks, this one rolls on for a good long while.", "Captain Flip", Usual));

        [Fact]
        public void AUsualOpenerAfterTheFirstSentenceStays() =>
            Assert.Equal(
                "Next up is a classic. Alright, GenWave!",
                SignInSpacing.WithoutSignIn("Next up is a classic. Alright, GenWave!", "Captain Flip", Usual));

        [Fact]
        public void TheStationNameAloneStays() =>
            Assert.Equal("You are listening to GenWave.", SignInSpacing.WithoutSignIn("You are listening to GenWave.", "Captain Flip", []));

        [Fact]
        public void OneWordOfTheNameStays() =>
            Assert.Equal("Let us flip it over to side two.", SignInSpacing.WithoutSignIn("Let us flip it over to side two.", "Captain Flip", []));

        [Fact]
        public void ALineWithoutASignInIsUnchanged() =>
            Assert.Equal("Here is a gentle one! Stay with us.", SignInSpacing.WithoutSignIn("Here is a gentle one! Stay with us.", "Captain Flip", Usual));
    }

    // F222.5 — a line that was only a sign-in
    public sealed class ScenarioALineThatWasOnlyASignIn
    {
        [Fact]
        public void IsNull() =>
            Assert.Null(SignInSpacing.WithoutSignIn("Alright, GenWave! Captain Flip here.", "Captain Flip", Usual));

        [Fact]
        public void ABlankLineIsNull() =>
            Assert.Null(SignInSpacing.WithoutSignIn("   ", "Captain Flip", Usual));
    }

    private static TalkRecentLine Recent(string text, int minutesAgo, long personaId = 1) => new(personaId, text, Now.AddMinutes(-minutesAgo));

    private static TalkSnapshot Before(string[]? usual, TalkList<string>? hidden, params TalkRecentLine[] recent) =>
        TalkSnapshots.DjLine(string.Empty) with
        {
            Lines = TalkList<TalkLine>.Empty,
            Speakers = new TalkList<TalkSpeaker>([new TalkSpeaker(1, "Captain Flip", TalkList<string>.Empty)]),
            RecentLines = new TalkList<TalkRecentLine>(recent),
            ShowsRecentLines = true,
            Openers = usual is null ? null : new TalkOpeners(new TalkList<string>(usual), TalkList<string>.Empty, false),
            HiddenOpeners = hidden,
        };

    private static async Task<string[]> BlockAsync(TalkSnapshot before)
    {
        var shaping = await new RepeatPhrasesRule(new RepetitionCheck()).ShapeAsync(before, CancellationToken.None);
        return shaping?.PromptNote?.Split('\n') ?? [];
    }

    // F222.5 — through the rule
    public sealed class ScenarioTheBlockThroughTheRule : IAsyncLifetime
    {
        private string[] block = [];

        public async Task InitializeAsync() =>
            block = await BlockAsync(Before(
                Usual, null,
                Recent("Alright, GenWave! Captain Flip here. That was the Cure.", 1),
                Recent("Alright, GenWave! Captain Flip here.", 2),
                Recent("Captain Flip again, the next one is for you.", 3),
                Recent("Here is a quiet one for the road.", 4)));

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void EachLineShowsWithoutItsSignIn() => Assert.Equal(
            [LlmPromptBuilder.RecentLinesHeading, "- That was the Cure.", "- Here is a quiet one for the road."],
            block);

        [Fact]
        public void AnEmptiedLineIsSkipped() => Assert.DoesNotContain(block, line => line.Contains("Captain Flip", StringComparison.Ordinal));
    }

    // F222.5 — the block still holds six lines when some are skipped
    public sealed class ScenarioSignInsDoNotShrinkTheBlock
    {
        [Fact]
        public async Task SixShownLinesAreTakenFromTheRowsAvailable()
        {
            var rows = Enumerable.Range(1, 10)
                .Select(n => Recent(n % 5 == 0 ? "Captain Flip here." : $"Plain line {n}.", n))
                .ToArray();
            var block = await BlockAsync(Before(null, null, rows));
            Assert.Equal(1 + LlmPromptBuilder.RecentLinesInPrompt, block.Length);
        }
    }

    // F220.31 — hidden openers keep working
    public sealed class ScenarioAHiddenOpener
    {
        [Fact]
        public async Task StillLeavesItsLinesOut()
        {
            var block = await BlockAsync(Before(
                null, new TalkList<string>(["monday been"]),
                Recent("Monday been grinding, so here is a gentle one.", 1),
                Recent("Something different for the afternoon.", 2)));
            Assert.Equal([LlmPromptBuilder.RecentLinesHeading, "- Something different for the afternoon."], block);
        }
    }

    // F220.31 — the hidden-opener filter checks the line as shown
    public sealed class ScenarioAHiddenOpenerBehindASignIn
    {
        [Fact]
        public async Task StillLeavesItsLineOut()
        {
            var block = await BlockAsync(Before(
                Usual, new TalkList<string>(["mondays been"]),
                Recent("Alright, GenWave! Monday's been grinding, here is a gentle one.", 1),
                Recent("Something different for the afternoon.", 2)));
            Assert.Equal([LlmPromptBuilder.RecentLinesHeading, "- Something different for the afternoon."], block);
        }
    }

    // F222.5 — no usual openers known yet
    public sealed class ScenarioNoUsualOpenersAreKnown
    {
        [Fact]
        public async Task OnlyTheNameSentenceGoes()
        {
            var block = await BlockAsync(Before(
                null, null,
                Recent("Alright, GenWave! Captain Flip here. That was the Cure.", 1)));
            Assert.Equal([LlmPromptBuilder.RecentLinesHeading, "- Alright, GenWave! That was the Cure."], block);
        }
    }
}
