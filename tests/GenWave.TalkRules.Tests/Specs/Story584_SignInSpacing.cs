// STORY-584 — Sign-in spacing (SPEC F222 · PLAN T835, T836)
//
// BDD specification — xUnit. The helper, the rule, the self-name gate and the rule book entry point.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureSignInSpacing
{
    private static readonly DateTimeOffset SignedAt = new(2026, 12, 17, 9, 0, 0, TimeSpan.FromHours(-6));

    private static readonly int Gap = SignInSpacing.GapAfter(1, SignedAt);

    private static TalkRecentLine Row(string text, long personaId = 1, int minutesAfter = 0) =>
        new(personaId, text, SignedAt.AddMinutes(minutesAfter));

    /// <summary>Newest first: <paramref name="plainLines"/> lines without a sign-in, then a sign-in.</summary>
    private static TalkList<TalkRecentLine> SignInThenPlain(int plainLines) =>
        new([.. Enumerable.Range(0, plainLines).Select(n => Row($"Here is song number {n}.", minutesAfter: plainLines - n)), Row("Flip here, good morning.")]);

    private static TalkSnapshot Line(string text, TalkList<TalkRecentLine>? recent = null, string[]? usual = null, bool tooFew = false) =>
        TalkSnapshots.DjLine(text) with
        {
            RecentLines = recent ?? TalkList<TalkRecentLine>.Empty,
            Openers = usual is null ? null : new TalkOpeners(new TalkList<string>(usual), TalkList<string>.Empty, tooFew),
        };

    private static async Task<string?> NoteAsync(TalkSnapshot snapshot) =>
        (await new SignInSpacingRule().ShapeAsync(snapshot, CancellationToken.None))?.PromptNote;

    // F222.1
    public sealed class ScenarioWhatCountsAsASignIn
    {
        [Fact]
        public void TheDjsNameInTheMiddleIs() =>
            Assert.True(SignInSpacing.IsSignIn("Well, this is Flip with the next one.", "Flip", []));

        [Fact]
        public void AUsualOpenerAtTheStartIs() =>
            Assert.True(SignInSpacing.IsSignIn("Oh gang, what a morning!", "Flip", ["oh gang"]));

        [Fact]
        public void TheStationNameAloneIsNot() =>
            Assert.False(SignInSpacing.IsSignIn("You are listening to GenWave.", "Flip", ["oh gang"]));

        [Fact]
        public void AUsualOpenerLaterInTheLineIsNot() =>
            Assert.False(SignInSpacing.IsSignIn("Well, oh gang, hello.", "Flip", ["oh gang"]));
    }

    // F222.2
    public sealed class ScenarioTheGap
    {
        [Fact]
        public void ItIsAlwaysFiveToTen()
        {
            var gaps = Enumerable.Range(0, 500).Select(n => SignInSpacing.GapAfter(n % 7, SignedAt.AddMinutes(n))).ToList();
            Assert.All(gaps, gap => Assert.InRange(gap, 5, 10));
        }

        [Fact]
        public void EveryGapFromFiveToTenIsUsed()
        {
            var gaps = Enumerable.Range(0, 500).Select(n => SignInSpacing.GapAfter(1, SignedAt.AddMinutes(n))).Distinct().Order().ToList();
            Assert.Equal([5, 6, 7, 8, 9, 10], gaps);
        }

        [Fact]
        public void ItIsTheSameTwice() =>
            Assert.Equal(SignInSpacing.GapAfter(3, SignedAt), SignInSpacing.GapAfter(3, SignedAt));
    }

    // F222.2
    public sealed class ScenarioWhenASignInIsDue
    {
        [Fact]
        public void WithNoSignInInTheRowsItIsDue() =>
            Assert.True(SignInSpacing.IsDue(Line("Hello.", new TalkList<TalkRecentLine>([Row("A plain line."), Row("Another plain line.")]))));

        [Fact]
        public void WithNoRowsAtAllItIsDue() =>
            Assert.True(SignInSpacing.IsDue(Line("Hello.")));

        [Fact]
        public void OnTheGthLineAfterTheSignInItIsDue() =>
            Assert.True(SignInSpacing.IsDue(Line("Hello.", SignInThenPlain(Gap - 1))));

        [Fact]
        public void LongAfterTheSignInItIsDue() =>
            Assert.True(SignInSpacing.IsDue(Line("Hello.", SignInThenPlain(Gap + 3))));

        [Fact]
        public void AFallbackRowCountsAsALine() =>
            Assert.True(SignInSpacing.IsDue(Line("Hello.", new TalkList<TalkRecentLine>(
                [.. Enumerable.Range(0, Gap - 1).Select(n => Row($"Template {n}.") with { Fallback = true }), Row("Flip here.")]))));
    }

    // F222.2
    public sealed class ScenarioWhenASignInIsNotDue
    {
        [Fact]
        public void TwoLinesAfterTheSignInItIsNot() =>
            Assert.False(SignInSpacing.IsDue(Line("Hello.", SignInThenPlain(1))));

        [Fact]
        public void OneLineBeforeTheGthItIsNot() =>
            Assert.False(SignInSpacing.IsDue(Line("Hello.", SignInThenPlain(Gap - 2))));

        [Fact]
        public void AnotherDjsRowsAreNotCounted()
        {
            var rows = new TalkList<TalkRecentLine>(
                [.. Enumerable.Range(0, Gap).Select(n => Row($"Rusty line {n}.", personaId: 2)), Row("Flip here, good morning.")]);
            Assert.False(SignInSpacing.IsDue(Line("Hello.", rows)));
        }

        [Fact]
        public void AnotherDjsSignInIsNotOurs()
        {
            var rows = new TalkList<TalkRecentLine>([Row("Flip here, good morning.", personaId: 2)]);
            Assert.True(SignInSpacing.IsDue(Line("Hello.", rows)));
        }

        [Fact]
        public void AUsualOpenerRowIsASignIn() =>
            Assert.False(SignInSpacing.IsDue(Line("Hello.", new TalkList<TalkRecentLine>([Row("Oh gang, hello again.")]), usual: ["oh gang"])));

        [Fact]
        public void TheNewestSignInDecides()
        {
            // Newest first: a sign-in one line ago, then a plain line, then an older sign-in that alone would be due.
            var rows = new TalkList<TalkRecentLine>(
                [Row("Flip here again."), .. Enumerable.Range(0, Gap).Select(n => Row($"Plain line {n}.")), Row("Flip here, good morning.")]);
            Assert.False(SignInSpacing.IsDue(Line("Hello.", rows)));
        }

        [Fact]
        public void AnOlderSignInDoesNotHideAnOldNewestOne()
        {
            // The newest sign-in is far back, so it is due even though an older sign-in sits right behind it.
            var rows = new TalkList<TalkRecentLine>(
                [.. Enumerable.Range(0, Gap + 1).Select(n => Row($"Plain line {n}.")), Row("Flip here again."), Row("Flip here, good morning.")]);
            Assert.True(SignInSpacing.IsDue(Line("Hello.", rows)));
        }

        [Fact]
        public void WithTooFewLinesTheOpenersAreIgnored() =>
            Assert.True(SignInSpacing.IsDue(Line("Hello.", new TalkList<TalkRecentLine>([Row("Oh gang, hello again.")]), usual: ["oh gang"], tooFew: true)));
    }

    // F222.3 — the shaping half
    public sealed class ScenarioTheNote
    {
        [Fact]
        public async Task WhenNotDueItNamesTheNameAndTheUsualOpener() =>
            Assert.Equal(
                "Don't say your name or open with \"oh gang\" in this line.",
                await NoteAsync(Line(string.Empty, SignInThenPlain(1), usual: ["oh gang"])));

        [Fact]
        public async Task WhenNotDueAndNoUsualOpenersItNamesTheNameOnly() =>
            Assert.Equal("Don't say your name in this line.", await NoteAsync(Line(string.Empty, SignInThenPlain(1))));

        [Fact]
        public async Task WhenDueThereIsNoNote() =>
            Assert.Null(await NoteAsync(Line(string.Empty, SignInThenPlain(Gap - 1), usual: ["oh gang"])));

        [Fact]
        public async Task APreviewIsStillShaped() =>
            Assert.NotNull(await NoteAsync(Line(string.Empty, SignInThenPlain(1)) with { Preview = true }));
    }

    // F222.2, F220.30 — a stored snapshot re-judges the same
    public sealed class ScenarioAStoredSnapshot
    {
        private static readonly TalkSnapshot Original = Line("Flip here again.", SignInThenPlain(1), usual: ["oh gang"]);
        private static readonly TalkSnapshot Stored = TalkSnapshotJson.Deserialize(TalkSnapshotJson.Serialize(Original));

        [Fact]
        public void IsStillNotDue() => Assert.False(SignInSpacing.IsDue(Stored));

        [Fact]
        public void IsJudgedTheSame() =>
            Assert.Equal(new SignInSpacingRule().Judge(Original)?.Evidence, new SignInSpacingRule().Judge(Stored)?.Evidence);

        [Fact]
        public void IsStillFlagged() => Assert.NotNull(new SignInSpacingRule().Judge(Stored));
    }

    // F222.3 — the judging half
    public sealed class ScenarioASignInThatIsNotDue
    {
        private readonly RuleFlag? flag = new SignInSpacingRule().Judge(Line("Alright, Flip here with a good one.", SignInThenPlain(1), usual: ["oh gang"]));

        [Fact]
        public void TheLineIsFlagged() => Assert.NotNull(flag);

        [Fact]
        public void TheFixAsksForNoNameAndNoOpener() =>
            Assert.Equal("Write the line again without your name and without starting \"oh gang\".", flag?.Ask);

        [Fact]
        public void TheEvidenceIsTheLine() => Assert.Equal("Alright, Flip here with a good one.", flag?.Evidence);
    }

    public sealed class ScenarioAUsualOpenerThatIsNotDue
    {
        [Fact]
        public void TheLineIsFlagged() =>
            Assert.NotNull(new SignInSpacingRule().Judge(Line("Oh gang, what a day.", SignInThenPlain(2), usual: ["oh gang"])));
    }

    // F222.3 — the sad paths
    public sealed class ScenarioNothingToFlag
    {
        private static readonly TalkSnapshot Signing = Line("Flip here again.", SignInThenPlain(1));

        [Fact]
        public void ASecondTryIsNotFlagged() => Assert.Null(new SignInSpacingRule().Judge(Signing with { Attempt = 2 }));

        [Fact]
        public void APreviewIsNotFlagged() => Assert.Null(new SignInSpacingRule().Judge(Signing with { Preview = true }));

        [Fact]
        public void ASignInThatIsDueIsNotFlagged() =>
            Assert.Null(new SignInSpacingRule().Judge(Line("Flip here again.", SignInThenPlain(Gap - 1))));

        [Fact]
        public void ALineWithNoSignInIsNotFlagged() =>
            Assert.Null(new SignInSpacingRule().Judge(Line("Here comes a song.", SignInThenPlain(1))));

        [Fact]
        public void TheStationNameAloneIsNotFlagged() =>
            Assert.Null(new SignInSpacingRule().Judge(Line("This is GenWave.", SignInThenPlain(1))));

        [Fact]
        public void AChatIsNotJudged() =>
            Assert.Null(new SignInSpacingRule().Judge(TalkSnapshots.Chat("Flip here.", "Hi.")));
    }

    // F222.4 — self-name only rolls when due
    public sealed class ScenarioTheSelfNameRoll
    {
        private static SelfNameRule NameRule(CountingSelfNameRoll roll) =>
            new(roll, new RosterPersonaStore("Flip"), new OneCardSource(null));

        private static TalkSnapshot Before(TalkList<TalkRecentLine> recent) => Line(string.Empty, recent) with { Lines = TalkList<TalkLine>.Empty };

        [Fact]
        public async Task WhenNotDueThereIsNoNoteEvenIfTheRollWouldLand() =>
            Assert.Null(await NameRule(new CountingSelfNameRoll(lands: true)).ShapeAsync(Before(SignInThenPlain(1)), CancellationToken.None));

        [Fact]
        public async Task WhenNotDueTheRollIsNotTaken()
        {
            var roll = new CountingSelfNameRoll(lands: true);
            await NameRule(roll).ShapeAsync(Before(SignInThenPlain(1)), CancellationToken.None);
            Assert.Equal(0, roll.Rolls);
        }

        [Fact]
        public async Task WhenDueTheRollIsTaken()
        {
            var roll = new CountingSelfNameRoll(lands: true);
            await NameRule(roll).ShapeAsync(Before(SignInThenPlain(Gap - 1)), CancellationToken.None);
            Assert.Equal(1, roll.Rolls);
        }
    }

    // The rule book is the door the writer goes through
    public sealed class ScenarioThroughTheRuleBook : IAsyncLifetime
    {
        private readonly TalkRuleBook book = new([new SignInSpacingRule()], new InMemoryTalkRuleSwitches(), NullLogger<TalkRuleBook>.Instance);
        private TalkShaping shaping = new(TalkList<string>.Empty, TalkMemos.Empty, TalkList<string>.Empty);
        private TalkList<RuleVerdict> verdicts = TalkList<RuleVerdict>.Empty;

        public async Task InitializeAsync()
        {
            shaping = await book.ShapeAsync(Line(string.Empty, SignInThenPlain(1)), CancellationToken.None);
            verdicts = await book.JudgeAsync(Line("Flip here again.", SignInThenPlain(1)), CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheRuleIsOnByDefaultAndShapesTheBreak() =>
            Assert.Equal("Don't say your name in this line.", shaping.PromptNotes.Single());

        [Fact]
        public void TheRuleIsOnByDefaultAndFlagsTheLine() =>
            Assert.NotNull(verdicts.Single(verdict => verdict.RuleId == "sign-in-spacing").Flag);
    }
}
