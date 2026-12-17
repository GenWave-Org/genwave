// STORY-573 — Varied openers (SPEC F220.31, amended 2026-12-06 · PLAN T807)
//
// BDD specification — xUnit.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureVariedOpeners
{
    private static TalkSnapshot Line(string text, string[] recent, string[]? usual = null, bool tooFew = false) =>
        TalkSnapshots.DjLine(text) with
        {
            Openers = new TalkOpeners(new TalkList<string>(usual ?? []), new TalkList<string>(recent), tooFew),
        };

    private static RuleFlag? Judge(TalkSnapshot snapshot) => new VariedOpenersRule().Judge(snapshot);

    private static async Task<string?> NoteAsync(TalkSnapshot snapshot) =>
        (await new VariedOpenersRule().ShapeAsync(snapshot, CancellationToken.None))?.PromptNote;

    // AC1 — an unusual opener already opens 2 of the DJ's last 4 lines this shift
    public sealed class ScenarioTheSameUnusualOpenerAgain
    {
        [Fact]
        public void TheNextLineIsFlagged()
        {
            var flag = Judge(Line("Ah, 2026 is humming along.", ["ah 2026", "ah 2026", "so here"]));
            Assert.NotNull(flag);
            Assert.Contains("ah 2026", flag.Ask, StringComparison.Ordinal);
        }
    }

    // F220.31 amended 12-07 — the second try is never flagged
    public sealed class ScenarioTheSecondTry
    {
        [Fact]
        public void ARepeatingOpenerOnTheReAskIsNotFlagged() =>
            Assert.Null(Judge(Line("Ah, 2026 is humming along.", ["ah 2026", "ah 2026", "ah 2026", "ah 2026"]) with { Attempt = 2 }));

        [Fact]
        public void TheSameOpenerOnTheFirstTryIsStillFlagged() =>
            Assert.NotNull(Judge(Line("Ah, 2026 is humming along.", ["ah 2026", "ah 2026", "ah 2026", "ah 2026"]) with { Attempt = 1 }));

        [Fact]
        public async Task TheReAskPromptIsStillShaped() =>
            Assert.Equal(
                "Don't start with: ah 2026",
                await NoteAsync(Line(string.Empty, ["ah 2026", "ah 2026", "so here"]) with { Attempt = 2 }));
    }

    // AC2 — the prompt
    public sealed class ScenarioThePromptIsShaped
    {
        [Fact]
        public async Task ItSaysDontStartWithTheRepeatingUnusualOpener()
        {
            var note = await NoteAsync(Line(string.Empty, ["ah 2026", "ah 2026", "so here", "next up"]));
            Assert.Equal("Don't start with: ah 2026", note);
        }

        [Fact]
        public async Task ItNeverListsAUsualOpener()
        {
            var note = await NoteAsync(Line(string.Empty, ["oh gang", "oh gang", "ah 2026", "ah 2026"], usual: ["oh gang"]));
            Assert.Equal("Don't start with: ah 2026", note);
        }

        [Fact]
        public async Task WithNoUnusualRepeatItAddsNothing()
        {
            Assert.Null(await NoteAsync(Line(string.Empty, ["ah 2026", "so here", "next up", "oh gang"])));
            Assert.Null(await NoteAsync(Line(string.Empty, ["oh gang", "oh gang", "oh gang"], usual: ["oh gang"])));
        }
    }

    // AC3 — a week shaped like 11-28→12-05, replayed. Synthetic: no station text.
    public sealed class ScenarioAWeekReplayed
    {
        private const int ShiftLength = 12;
        private const int Shifts = 14;

        private static readonly string[] Pool = [.. Enumerable.Range(0, 40).Select(n => $"opener{n} word")];

        /// <summary>One DJ's week: a signature opener on <paramref name="signaturePercent"/> of lines, the rest from a wide pool.</summary>
        private static List<List<string>> Week(int seed, int signaturePercent)
        {
            var random = new Random(seed);
            var week = Enumerable.Range(0, Shifts).Select(_ => Enumerable.Range(0, ShiftLength)
                .Select(_ => random.Next(100) < signaturePercent ? "oh gang" : Pool[random.Next(Pool.Length)])
                .ToList()).ToList();
            // One real tic per week: an unusual opener three lines running, so the replay has something to flag.
            week[5][4] = week[5][5] = week[5][6] = "so here";
            return week;
        }

        /// <summary>Usual openers as the reader computes them: lines from the 7 days before the current shift only.</summary>
        private static string[] UsualOf(List<List<string>> week, int currentShift = Shifts - 1)
        {
            var all = week.Take(currentShift).SelectMany(shift => shift).ToList();
            return [.. all.GroupBy(opener => opener).Where(group => group.Count() * 100 >= all.Count * TalkOpeners.UsualMinimumPercent).Select(group => group.Key)];
        }

        private static (int Flagged, int Total) Replay(List<List<string>> week)
        {
            var flagged = 0;
            for (var current = 0; current < week.Count; current++)
            {
                var shift = week[current];
                var usual = UsualOf(week, current);
                var tooFew = current * ShiftLength < 20;
                for (var index = 0; index < shift.Count; index++)
                {
                    var recent = shift.Take(index).TakeLast(4).Reverse().ToArray();
                    if (Judge(Line(shift[index] + " and on we go", recent, usual, tooFew)) is not null)
                        flagged++;
                }
            }

            return (flagged, week.Sum(shift => shift.Count));
        }

        [Fact]
        public void UnderFivePercentOfDjLinesAreFlagged()
        {
            var flagged = 0;
            var total = 0;
            foreach (var (seed, share) in new[] { (1, 30), (2, 60), (3, 92) })
            {
                var (djFlagged, djTotal) = Replay(Week(seed, share));
                flagged += djFlagged;
                total += djTotal;
            }

            Assert.True(flagged > 0, "the replay should flag some lines");
            Assert.True(flagged * 100 < total * 5, $"{flagged} of {total} flagged");
        }

        [Fact]
        public void AnAhTwentyTwentySixRunIsFlagged()
        {
            var week = Week(4, 30);
            week[0] = [.. week[0].Take(3).Concat(["ah 2026", "ah 2026", "ah 2026"]).Concat(week[0].Skip(6))];
            var usual = UsualOf(week);

            Assert.DoesNotContain("ah 2026", usual);
            Assert.Null(Judge(Line("Ah, 2026, again.", ["ah 2026"], usual)));
            Assert.NotNull(Judge(Line("Ah, 2026, again.", ["ah 2026", "ah 2026"], usual)));
            Assert.NotNull(Judge(Line("Ah, 2026, again.", ["ah 2026", "ah 2026", "ah 2026"], usual)));
        }
    }

    // The admin page text and the usual-opener share are one number
    public sealed class ScenarioTheAdminPageText
    {
        [Fact]
        public void ItSaysAnOpenerIsUsualFromTenPercent() =>
            Assert.Contains("start at least 10% of the week's lines with", new VariedOpenersRule().Describe().WhatItDoes);
    }

    // Sad path
    // AC5 — a signature greeting opens five lines in a row
    public sealed class ScenarioASignatureGreeting
    {
        [Fact]
        public void NoFlag() =>
            Assert.Null(Judge(Line("Oh, gang, here we go.", ["oh gang", "oh gang", "oh gang", "oh gang"], usual: ["oh gang"])));
    }

    // Sad path
    // AC6 — another DJ used that opener
    public sealed class ScenarioAnotherDjsOpener
    {
        // The reader filters by persona: see Story575 AnotherDjsLinesInTheSameShiftAreLeftOut (Recent) and
        // ScenarioAnotherDjsWeek.TheirOpenerIsNotUsualForThisDj / TheirLinesDoNotCountTowardTheTwentyLineMinimum (Usual).
        // At rule level, an empty Recent gives no flag.
        [Fact]
        public void NoFlag() => Assert.Null(Judge(Line("Ah, 2026, again.", [])));
    }

    // Sad path
    // AC7 — the same opener only in an earlier shift
    public sealed class ScenarioAnEarlierShift
    {
        // The reader reads this shift only, so an earlier shift's openers are not in Recent.
        [Fact]
        public void NoFlag() => Assert.Null(Judge(Line("Ah, 2026, again.", ["so here", "next up"])));
    }

    // Sad path
    // AC8 — a snapshot with no opener inputs
    public sealed class ScenarioNoOpenerInputs
    {
        [Fact]
        public async Task NoFlag()
        {
            var snapshot = TalkSnapshots.DjLine("Ah, 2026, again.");
            Assert.Null(snapshot.Openers);
            Assert.Null(Judge(snapshot));
            Assert.Null(await NoteAsync(snapshot));
        }

        [Fact]
        public async Task TooFewLinesAbstains()
        {
            var snapshot = Line("Ah, 2026, again.", ["ah 2026", "ah 2026"], tooFew: true);
            Assert.Null(Judge(snapshot));
            Assert.Null(await NoteAsync(snapshot));
        }
    }

    // Sad path
    // AC9 — a one-word line
    public sealed class ScenarioAOneWordLine
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge(Line("Ah", ["ah 2026", "ah 2026"])));
    }
}
