// STORY-581 AC6 — How often a word aired last week (SPEC F221.16 · PLAN T828)
//
// BDD specification — xUnit, over a fake paged check store and a fake clock.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;
using Microsoft.Extensions.Time.Testing;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureWordUsage
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static TalkWordUsage Usage(PagedCheckStore store, string entry)
    {
        var counter = new TalkWordUsageCounter(store, new FakeTimeProvider(Now));
        return counter.UsageAsync(entry, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static TalkWordUsage Usage(IReadOnlyList<TalkCheckEntry> rows, string entry = "timeless") => Usage(new PagedCheckStore(rows), entry);

    private static TalkCheckEntry Row(
        long id, double ageDays, TalkSnapshot snapshot, TalkOutcome outcome = TalkOutcome.Accepted, string? cleaned = "cleaned")
    {
        var entry = CheckEntries.Entry(id, snapshot);
        return entry with
        {
            CheckedAt = Now - TimeSpan.FromDays(ageDays),
            Record = entry.Record with { Outcome = outcome, Cleaned = cleaned },
        };
    }

    private static TalkSnapshot Dj(string text, long id = 1, string name = "Flip") =>
        TalkSnapshots.DjLine(text) with
        {
            Lines = new TalkList<TalkLine>([new TalkLine(name, text)]),
            Speakers = new TalkList<TalkSpeaker>([new TalkSpeaker(id, name, TalkList<string>.Empty)]),
        };

    private static TalkSnapshot Chat(string host, string neighbor, TalkList<string>? hostPhrases = null) =>
        TalkSnapshots.Chat(host, neighbor) with
        {
            Speakers = new TalkList<TalkSpeaker>(
            [
                new TalkSpeaker(1, "Flip", hostPhrases ?? TalkList<string>.Empty),
                new TalkSpeaker(2, "Sal", TalkList<string>.Empty),
            ]),
            Chat = new TalkChatFields(60, 200, 15, 1, 2, TalkList<int>.Empty),
        };

    // AC6 — a week of stored rows: 4 lines hold "timeless" (3 DJ lines, 1 chat) among 7 that aired
    private static readonly IReadOnlyList<TalkCheckEntry> AWeek =
    [
        Row(1, 1, Dj("A timeless song.")),
        Row(2, 2, Dj("Timeless!", 2, "Sal")),
        Row(3, 3, Dj("Here is another one.")),
        Row(4, 4, Chat("Good morning.", "So timeless, this one.")),
        Row(5, 5, Dj("Timeless again, friends.", 3, "Rusty")),
        Row(6, 5.5, Dj("What a journey.") with { Track = new TalkTrack("Timeless", "Somebody", null, null, null) }),
        Row(7, 6, Dj("Something new.")),
    ];

    public sealed class ScenarioAWeekOfRows
    {
        private readonly TalkWordUsage usage = Usage(AWeek);

        [Fact]
        public void TheCountEqualsTheRulesOwnMatches() =>
            Assert.Equal(
                AWeek.Count(row => TalkWordMatcher.Find(row.Record.Snapshot, ["timeless"]).Count > 0),
                usage.LinesWithEntry);

        [Fact]
        public void ItCountsTheLinesWithTheEntry() => Assert.Equal(4, usage.LinesWithEntry);

        [Fact]
        public void ItCountsTheLinesChecked() => Assert.Equal(7, usage.LinesChecked);

        [Fact]
        public void ItCountsTheDjs() => Assert.Equal(3, usage.Djs);

        [Fact]
        public void TheExamplesAreTheThreeNewest() =>
            Assert.Equal(
                ["A timeless song.", "Timeless!", "So timeless, this one."],
                usage.Examples.Select(example => example.Said));

        [Fact]
        public void AnExampleNamesWhoSaidIt() =>
            Assert.Equal(["Flip", "Sal", "Sal"], usage.Examples.Select(example => example.Speaker));
    }

    // Only one example per row, tags stripped
    public sealed class ScenarioAnExample
    {
        private readonly TalkWordUsage usage = Usage([Row(1, 1, Dj("[sigh] A timeless song. Timeless, I say."))]);

        [Fact]
        public void HasSoundTagsStripped() => Assert.Equal("A timeless song. Timeless, I say.", Assert.Single(usage.Examples).Said);
    }

    // Sad path
    // rows that do not count
    public sealed class ScenarioRowsThatDoNotCount
    {
        private static TalkWordUsage UsageOf(TalkCheckEntry row) => Usage([row, Row(99, 1, Dj("Plain talk."))]);

        [Fact]
        public void ALineThatDidNotAirIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 1, Dj("A timeless song."), TalkOutcome.ReAsked)).LinesWithEntry);

        [Fact]
        public void ATemplateLineIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 1, Dj("A timeless song."), TalkOutcome.Template)).LinesWithEntry);

        [Fact]
        public void ALineThatDidNotAirIsNotChecked() =>
            Assert.Equal(1, UsageOf(Row(1, 1, Dj("A timeless song."), TalkOutcome.Dropped)).LinesChecked);

        [Fact]
        public void ARowWithNoCleanedTextIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 1, Dj("A timeless song."), cleaned: null)).LinesWithEntry);

        [Fact]
        public void AnAdIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 1, CheckEntries.Ad("A timeless song."))).LinesWithEntry);

        [Fact]
        public void AnAdIsNotChecked() =>
            Assert.Equal(1, UsageOf(Row(1, 1, CheckEntries.Ad("A timeless song."))).LinesChecked);

        [Fact]
        public void APreviewIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 1, Dj("A timeless song.") with { Preview = true })).LinesWithEntry);

        [Fact]
        public void APreviewIsNotChecked() =>
            Assert.Equal(1, UsageOf(Row(1, 1, Dj("A timeless song.") with { Preview = true })).LinesChecked);

        [Fact]
        public void ARowOverSevenDaysOldIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 8, Dj("A timeless song."))).LinesWithEntry);

        [Fact]
        public void ARowJustInsideSevenDaysCounts() =>
            Assert.Equal(1, UsageOf(Row(1, 6.9, Dj("A timeless song."))).LinesWithEntry);

        [Fact]
        public void AUseInsideANameIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 1, Dj("What a timeless tune.") with { Track = new TalkTrack("Timeless", "Somebody", null, null, null) })).LinesWithEntry);

        [Fact]
        public void ALineWithTheSpeakersOwnCardPhraseIsLeftOut() =>
            Assert.Equal(
                0,
                UsageOf(Row(1, 1, Dj("Timeless.") with { Speakers = new TalkList<TalkSpeaker>([new TalkSpeaker(1, "Flip", new TalkList<string>(["Timeless!"]))]) })).LinesWithEntry);

        [Fact]
        public void AWordHeldInsideALongerOneIsLeftOut() =>
            Assert.Equal(0, UsageOf(Row(1, 1, Dj("Timelessly yours."))).LinesWithEntry);
    }

    // A second try that aired counts, and a row is one line
    public sealed class ScenarioSecondTriesAndChats
    {
        [Fact]
        public void ASecondTryThatAiredCounts() =>
            Assert.Equal(1, Usage([Row(1, 1, Dj("A timeless song.") with { Attempt = 2 })]).LinesWithEntry);

        [Fact]
        public void AChatIsOneLineNoMatterHowManyOfItsLinesHoldTheEntry() =>
            Assert.Equal(1, Usage([Row(1, 1, Chat("Timeless.", "Truly timeless."))]).LinesWithEntry);

        [Fact]
        public void AChatIsOneLineChecked() =>
            Assert.Equal(1, Usage([Row(1, 1, Chat("Timeless.", "Truly timeless."))]).LinesChecked);

        [Fact]
        public void ADjSayingItTwiceIsOneDj() =>
            Assert.Equal(1, Usage([Row(1, 1, Dj("Timeless, timeless."))]).Djs);

        [Fact]
        public void BothDjsOfAChatCount() =>
            Assert.Equal(2, Usage([Row(1, 1, Chat("Timeless.", "Truly timeless."))]).Djs);

        [Fact]
        public void TheExampleIsTheLineThatHoldsTheEntry() =>
            Assert.Equal("So timeless.", Assert.Single(Usage([Row(1, 1, Chat("Hello there.", "So timeless."))]).Examples).Said);
    }

    // Examples go by when the row was written, then the line that comes first
    public sealed class ScenarioWhichExample
    {
        [Fact]
        public void TheNewestWrittenComesFirstWhateverItsId() =>
            Assert.Equal(
                ["Timeless, newest.", "Timeless, middle.", "Timeless, oldest."],
                Usage([Row(1, 3, Dj("Timeless, oldest.")), Row(2, 1, Dj("Timeless, newest.")), Row(3, 2, Dj("Timeless, middle."))]).Examples.Select(e => e.Said));

        [Fact]
        public void ARowGivesTheFirstLineThatHoldsTheEntry() =>
            Assert.Equal("Timeless one.", Assert.Single(Usage([Row(1, 1, Chat("Timeless one.", "Truly timeless."))]).Examples).Said);
    }

    // A card phrase in a chat: the other DJ counts, the owner of the phrase does not
    public sealed class ScenarioACardPhraseInAChat
    {
        private static readonly TalkList<string> Legendary = new(["Legendary!"]);

        private readonly TalkWordUsage usage = Usage(
        [
            Row(1, 1, Chat("Legendary!", "Legendary, indeed.", Legendary)),
            Row(2, 2, Chat("Legendary!", "Nothing to add.", Legendary)),
        ], "legendary");

        [Fact]
        public void OnlyTheChatWhereTheOtherDjSaidItCounts() => Assert.Equal(1, usage.LinesWithEntry);

        [Fact]
        public void OnlyTheOtherDjIsCounted() => Assert.Equal(1, usage.Djs);

        [Fact]
        public void TheExampleIsTheOtherDjs() => Assert.Equal("Sal", Assert.Single(usage.Examples).Speaker);
    }

    // The entry is tidied as the list tidies it, and need not be on the list
    public sealed class ScenarioTheEntry
    {
        [Fact]
        public void NeedNotBeOnTheList() => Assert.Equal(1, Usage([Row(1, 1, Dj("What a banger."))], "banger").LinesWithEntry);

        [Fact]
        public void IsTidiedLikeAListEntry() => Assert.Equal("get ready to", Usage([], "Get READY, to!").Entry);

        [Fact]
        public void ATidiedPhraseMatches() =>
            Assert.Equal(1, Usage([Row(1, 1, Dj("Get ready to dance."))], "Get READY, to!").LinesWithEntry);

        [Fact]
        public void WithNoWordsIsRefusedWithAReason() =>
            Assert.Equal("Type a word or phrase to see how often it aired.", Usage([Row(1, 1, Dj("Hello."))], " !? ").Reason);

        [Fact]
        public void WithNoWordsReadsNoRows()
        {
            var store = new PagedCheckStore([Row(1, 1, Dj("Hello."))]);
            Usage(store, " !? ");
            Assert.Equal(0, store.LargestLimitAsked);
        }

        [Fact]
        public void ACountedEntryHasNoReason() => Assert.Null(Usage([Row(1, 1, Dj("Timeless."))]).Reason);
    }

    // More than one page
    public sealed class ScenarioMoreThanOnePage
    {
        private static readonly PagedCheckStore Store = new(
            [.. Enumerable.Range(1, 2300).Select(id => Row(id, 1, Dj(id % 2 == 0 ? "Timeless." : "Plain talk.")))]);

        private readonly TalkWordUsage usage = Usage(Store, "timeless");

        [Fact]
        public void EveryPageIsCounted() => Assert.Equal(1150, usage.LinesWithEntry);

        [Fact]
        public void EveryPageIsChecked() => Assert.Equal(2300, usage.LinesChecked);

        [Fact]
        public void NoPageIsLargerThanTheStoreAllows() => Assert.Equal(ITalkCheckStore.MaxPageSize, Store.LargestLimitAsked);

        [Fact]
        public void TheLogIsNeverReadInOnePiece() => Assert.Equal(0, Store.UnboundedReads);

        [Fact]
        public void NothingIsWritten() => Assert.Equal(0, Store.Appends);
    }

    // The matcher beneath it
    public sealed class ScenarioTheMatcher
    {
        [Fact]
        public void ASoundTagIsNotTalk() =>
            Assert.Empty(TalkWordMatcher.Find(Dj("[timeless sigh] Hello there."), ["timeless"]));

        [Fact]
        public void AnEntryGivenTwiceIsFoundOnce() =>
            Assert.Equal(["timeless"], TalkWordMatcher.Find(Dj("A timeless song."), ["timeless", "timeless"]));
    }
}
