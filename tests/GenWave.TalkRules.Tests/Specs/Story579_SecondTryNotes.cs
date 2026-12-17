// STORY-579 — Every second try knows the list: the rule book and the rule's note (SPEC F221.8 · PLAN T818, T819)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;
using GenWave.TestSupport.Fakes;
using Microsoft.Extensions.Logging;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureSecondTryNotes
{
    private static TalkRuleBook BookOf(
        InMemoryTalkRuleSwitches switches, CapturingLogger<TalkRuleBook> logger, params ITalkRule[] rules) =>
        new(rules, switches, logger);

    private static ValueTask<TalkList<string>> NotesOf(TalkRuleBook book, TalkSnapshot? first = null) =>
        book.ReaskNotesAsync(first ?? TalkSnapshots.DjLine("Hello."), CancellationToken.None);

    // AC2 — two switched-on rules offer a note
    public sealed class ScenarioTwoNotes
    {
        [Fact]
        public async Task TheyAreSortedByRuleId()
        {
            var book = BookOf(
                new InMemoryTalkRuleSwitches(),
                new CapturingLogger<TalkRuleBook>(),
                new ReaskNoteFixtureRuleB(),
                new ReaskNoteFixtureRuleA());
            Assert.Equal(["First.", "Second."], await NotesOf(book));
        }
    }

    // AC1 — the overused-words note
    public sealed class ScenarioTheOverusedWordsNote
    {
        [Fact(Skip = "pending: T819")]
        public void ItNamesTheWholeList() { }

        [Fact(Skip = "pending: T819")]
        public void ItIsOfferedWhenAnotherRuleFlaggedTheLine() { }
    }

    // Sad path
    // AC5 — nothing to add
    public sealed class ScenarioNothingToAdd
    {
        [Fact]
        public async Task ASwitchedOffRuleAddsNone()
        {
            var switches = new InMemoryTalkRuleSwitches();
            await switches.SetAsync("fixture-reask-a", TalkKinds.DjLine, false, CancellationToken.None);
            var book = BookOf(
                switches,
                new CapturingLogger<TalkRuleBook>(),
                new ReaskNoteFixtureRuleA(),
                new ReaskNoteFixtureRuleB());
            Assert.Equal(["Second."], await NotesOf(book));
        }

        [Fact]
        public async Task ARuleThatDoesNotCoverTheKindAddsNone()
        {
            var switches = new InMemoryTalkRuleSwitches();
            await switches.SetAsync("fixture-reask-chat-only", TalkKinds.DjLine, true, CancellationToken.None);
            var book = BookOf(
                switches,
                new CapturingLogger<TalkRuleBook>(),
                new ChatOnlyReaskNoteFixtureRule());
            Assert.Empty(await NotesOf(book));
        }

        [Fact]
        public async Task ABlankNoteAddsNone()
        {
            var book = BookOf(
                new InMemoryTalkRuleSwitches(),
                new CapturingLogger<TalkRuleBook>(),
                new BlankReaskNoteFixtureRule(),
                new NoReaskNoteFixtureRule());
            Assert.Empty(await NotesOf(book));
        }

        [Fact(Skip = "pending: T819")]
        public void AnEmptyListAddsNone() { }
    }

    // Sad path
    // AC6 — a note that throws
    public sealed class ScenarioAThrowingNote
    {
        private static async Task<(TalkList<string> Notes, CapturingLogger<TalkRuleBook> Logger)> RunAsync()
        {
            var logger = new CapturingLogger<TalkRuleBook>();
            var book = BookOf(
                new InMemoryTalkRuleSwitches(),
                logger,
                new ThrowingReaskNoteFixtureRule(),
                new ReaskNoteFixtureRuleA());
            return (await NotesOf(book), logger);
        }

        [Fact]
        public async Task TheOtherNotesAreKept() => Assert.Equal(["First."], (await RunAsync()).Notes);

        [Fact]
        public async Task AWarningNamesTheRule() =>
            Assert.Contains(
                (await RunAsync()).Logger.Entries,
                e => e.Level == LogLevel.Warning && e.Message.Contains("fixture-note-throws"));
    }
}
