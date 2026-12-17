// STORY-581 AC1, AC3, AC5, AC7, AC9, AC11, AC12 — Shipped entries plus the owner's changes (SPEC F221.10, .12, .15 · PLAN T827)
//
// BDD specification — xUnit, over a fake change store.

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureTheOwnersList
{
    private static readonly TalkList<string> Shipped = ShippedTalkWords.Entries;

    private static TalkWordList ListOver(RecordingTalkWordChanges changes, CapturingLogger<TalkWordList>? logger = null) =>
        new(changes, logger ?? new CapturingLogger<TalkWordList>());

    // AC1 — one entry added, one shipped entry removed
    public sealed class ScenarioTheListIsRead : IAsyncLifetime
    {
        private TalkWordListing listing = new(TalkList<TalkWordEntry>.Empty, TalkList<string>.Empty);

        public async Task InitializeAsync() =>
            listing = await ListOver(new RecordingTalkWordChanges().With("banger", true).With("journey", false))
                .ReadAsync(CancellationToken.None);

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void AnAddedEntryIsMarkedAdded() =>
            Assert.Equal(new TalkWordEntry("banger", false), Assert.Single(listing.OnTheList, e => e.Text == "banger"));

        [Fact]
        public void AShippedEntryIsMarkedShipped() =>
            Assert.Equal(new TalkWordEntry("timeless", true), Assert.Single(listing.OnTheList, e => e.Text == "timeless"));

        [Fact]
        public void ARemovedEntryIsOffTheList() =>
            Assert.DoesNotContain(listing.OnTheList, e => e.Text == "journey");

        [Fact]
        public void ARemovedEntryIsReportedAsRemoved() =>
            Assert.Equal(["journey"], listing.RemovedShipped);

        [Fact]
        public void ShippedEntriesComeFirstInShippedOrderThenAddedOnes() =>
            Assert.Equal(
                Shipped.Where(s => s != "journey").Append("banger"),
                listing.OnTheList.Select(e => e.Text));
    }

    // Stable order of added entries
    public sealed class ScenarioAddedEntriesKeepAStableOrder
    {
        [Fact]
        public async Task TheyAreInAlphabeticalOrder()
        {
            var listing = await ListOver(new RecordingTalkWordChanges().With("zing", true).With("banger", true).With("mellow", true))
                .ReadAsync(CancellationToken.None);

            Assert.Equal(["banger", "mellow", "zing"], listing.OnTheList.Where(e => !e.Shipped).Select(e => e.Text));
        }
    }

    // A word a later release ships that the owner had added
    public sealed class ScenarioAnAddedEntryIsLaterShipped
    {
        [Fact]
        public async Task ItIsMarkedShipped()
        {
            var listing = await ListOver(new RecordingTalkWordChanges().With("timeless", true)).ReadAsync(CancellationToken.None);

            Assert.True(Assert.Single(listing.OnTheList, e => e.Text == "timeless").Shipped);
        }

        [Fact]
        public async Task ItIsOnTheListOnce()
        {
            var listing = await ListOver(new RecordingTalkWordChanges().With("timeless", true)).ReadAsync(CancellationToken.None);

            Assert.Single(listing.OnTheList, e => e.Text == "timeless");
        }
    }

    // A removal row for an entry that is not shipped
    public sealed class ScenarioARemovalOfAnEntryThatIsNotShipped : IAsyncLifetime
    {
        private TalkWordListing listing = new(TalkList<TalkWordEntry>.Empty, TalkList<string>.Empty);

        public async Task InitializeAsync() =>
            listing = await ListOver(new RecordingTalkWordChanges().With("banger", false)).ReadAsync(CancellationToken.None);

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ItIsNotOnTheList() => Assert.DoesNotContain(listing.OnTheList, e => e.Text == "banger");

        [Fact]
        public void ItIsNotReportedAsRemoved() => Assert.Empty(listing.RemovedShipped);
    }

    // AC3 — "Get READY, to!"
    public sealed class ScenarioAnEntryIsTidied
    {
        [Fact]
        public async Task ItIsStoredAsGetReadyTo()
        {
            var changes = new RecordingTalkWordChanges().With("get ready to", false);

            await ListOver(changes).AddAsync("Get READY, to!", CancellationToken.None);

            Assert.Equal(["clear get ready to"], changes.Writes);
        }

        [Fact]
        public async Task AnAddedEntryIsReportedTidied()
        {
            var result = await ListOver(new RecordingTalkWordChanges()).AddAsync("  BANGER!! ", CancellationToken.None);

            Assert.Equal(TalkWordAddResult.Added("banger"), result);
        }
    }

    // AC5 — a removed shipped entry is added
    public sealed class ScenarioPutBack
    {
        [Fact]
        public async Task ItIsOnTheListAsShipped()
        {
            var changes = new RecordingTalkWordChanges().With("journey", false);
            var list = ListOver(changes);

            await list.AddAsync("Journey", CancellationToken.None);

            Assert.Equal(new TalkWordEntry("journey", true), Assert.Single((await list.ReadAsync(CancellationToken.None)).OnTheList, e => e.Text == "journey"));
        }

        [Fact]
        public async Task TheRemovalIsCleared()
        {
            var changes = new RecordingTalkWordChanges().With("journey", false);

            await ListOver(changes).AddAsync("journey", CancellationToken.None);

            Assert.Equal(["clear journey"], changes.Writes);
        }
    }

    // AC7 — an entry already on the list
    public sealed class ScenarioAlreadyThere
    {
        [Fact]
        public async Task NothingIsStored()
        {
            var changes = new RecordingTalkWordChanges();

            await ListOver(changes).AddAsync("Timeless", CancellationToken.None);

            Assert.Empty(changes.Writes);
        }

        [Fact]
        public async Task ItIsReportedAsAlreadyThere()
        {
            var result = await ListOver(new RecordingTalkWordChanges().With("banger", true)).AddAsync("banger", CancellationToken.None);

            Assert.Equal(TalkWordAddOutcome.AlreadyThere, result.Outcome);
        }
    }

    // Adding a new entry
    public sealed class ScenarioANewEntryIsAdded
    {
        [Fact]
        public async Task ItIsStoredAsListed()
        {
            var changes = new RecordingTalkWordChanges();

            await ListOver(changes).AddAsync("banger", CancellationToken.None);

            Assert.Equal(["set banger true"], changes.Writes);
        }
    }

    // Remove
    public sealed class ScenarioAnEntryIsRemoved
    {
        [Fact]
        public async Task AShippedEntryIsStoredAsRemoved()
        {
            var changes = new RecordingTalkWordChanges();

            await ListOver(changes).RemoveAsync("Timeless!", CancellationToken.None);

            Assert.Equal(["set timeless false"], changes.Writes);
        }

        [Fact]
        public async Task ItIsReportedAsRemoved() =>
            Assert.Equal(TalkWordRemoveResult.Removed, await ListOver(new RecordingTalkWordChanges()).RemoveAsync("timeless", CancellationToken.None));

        [Fact]
        public async Task AnAddedEntryHasItsChangeCleared()
        {
            var changes = new RecordingTalkWordChanges().With("banger", true);

            await ListOver(changes).RemoveAsync("banger", CancellationToken.None);

            Assert.Equal(["clear banger"], changes.Writes);
        }
    }

    // Sad path — removing an entry that is not on the list
    public sealed class ScenarioRemovingAnEntryNotOnTheList
    {
        [Fact]
        public async Task ItIsReportedAsNotOnTheList()
        {
            var result = await ListOver(new RecordingTalkWordChanges()).RemoveAsync("banger", CancellationToken.None);

            Assert.Equal(TalkWordRemoveResult.NotOnTheList, result);
        }

        [Fact]
        public async Task NothingIsStored()
        {
            var changes = new RecordingTalkWordChanges();

            await ListOver(changes).RemoveAsync("banger", CancellationToken.None);

            Assert.Empty(changes.Writes);
        }

        [Fact]
        public async Task ARemovedShippedEntryIsNotOnTheList()
        {
            var result = await ListOver(new RecordingTalkWordChanges().With("journey", false)).RemoveAsync("journey", CancellationToken.None);

            Assert.Equal(TalkWordRemoveResult.NotOnTheList, result);
        }
    }

    // Sad path
    // AC9 — a bad entry
    public sealed class ScenarioABadEntry
    {
        private static async Task<TalkWordAddResult> AddAsync(string text, RecordingTalkWordChanges? changes = null) =>
            await ListOver(changes ?? new RecordingTalkWordChanges()).AddAsync(text, CancellationToken.None);

        [Fact]
        public async Task NoWordsIsRefused() =>
            Assert.Equal(TalkWordAddOutcome.Refused, (await AddAsync(" !?, ")).Outcome);

        [Fact]
        public async Task SixWordsIsRefused() =>
            Assert.Equal(TalkWordAddOutcome.Refused, (await AddAsync("one two three four five six")).Outcome);

        [Fact]
        public async Task FiveWordsIsAccepted() =>
            Assert.Equal(TalkWordAddOutcome.Added, (await AddAsync("one two three four five")).Outcome);

        [Fact]
        public async Task SixtyOneCharactersIsRefused() =>
            Assert.Equal(TalkWordAddOutcome.Refused, (await AddAsync(new string('a', 30) + " " + new string('b', 30))).Outcome);

        [Fact]
        public async Task SixtyCharactersIsAccepted() =>
            Assert.Equal(TalkWordAddOutcome.Added, (await AddAsync(new string('a', 30) + " " + new string('b', 29))).Outcome);

        [Fact]
        public async Task TheHundredAndFirstEntryIsRefused() =>
            Assert.Equal(TalkWordAddOutcome.Refused, (await AddAsync("banger", FullList())).Outcome);

        [Fact]
        public async Task TheHundredthEntryIsAccepted() =>
            Assert.Equal(TalkWordAddOutcome.Added, (await AddAsync("banger", FullList(99))).Outcome);

        [Fact]
        public async Task APutBackCountsTowardsTheHundred() =>
            Assert.Equal(TalkWordAddOutcome.Refused, (await AddAsync("journey", FullList(101).With("journey", false))).Outcome);

        [Fact]
        public async Task ARefusalStoresNothing()
        {
            var changes = new RecordingTalkWordChanges();

            await AddAsync("one two three four five six", changes);

            Assert.Empty(changes.Writes);
        }

        [Theory]
        [InlineData("")]
        [InlineData("one two three four five six")]
        [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
        public async Task TheReasonIsAFullSentenceWithACapital(string text)
        {
            var reason = (await AddAsync(text)).Reason;

            Assert.Matches(@"^\p{Lu}.*\.$", reason);
        }

        [Fact]
        public async Task TheListFullReasonIsAFullSentenceWithACapital() =>
            Assert.Matches(@"^\p{Lu}.*\.$", (await AddAsync("banger", FullList())).Reason);

        // Added entries that bring the whole list to exactly this many.
        private static RecordingTalkWordChanges FullList(int total = 100)
        {
            var changes = new RecordingTalkWordChanges();
            for (var i = 0; i < total - Shipped.Count; i++)
            {
                changes.With($"extra{i:000}", true);
            }

            return changes;
        }
    }

    // Two adds at once on a list with room for one
    public sealed class ScenarioTwoAddsAtOnce
    {
        [Fact]
        public async Task TheListNeverPassesAHundred()
        {
            var changes = new RecordingTalkWordChanges();
            for (var i = 0; i < 99 - Shipped.Count; i++)
            {
                changes.With($"extra{i:000}", true);
            }

            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            changes.HoldReads = hold;
            var list = ListOver(changes);

            // Each add runs on to the store's read before it returns here, so with no gate both reads are open at once.
            var adds = Task.WhenAll(
                list.AddAsync("first", CancellationToken.None),
                list.AddAsync("second", CancellationToken.None));
            hold.SetResult();
            await adds;

            Assert.Equal(100, (await list.ReadAsync(CancellationToken.None)).OnTheList.Count);
        }
    }

    // Sad path
    // AC11 — an entry with a line break
    public sealed class ScenarioALineBreak
    {
        [Fact]
        public async Task NoLineBreakIsStored()
        {
            var changes = new RecordingTalkWordChanges();

            await ListOver(changes).AddAsync("big\r\nbanger", CancellationToken.None);

            Assert.Equal(["set big banger true"], changes.Writes);
        }

        [Fact]
        public async Task PunctuationDoesNotSurvive()
        {
            var changes = new RecordingTalkWordChanges();

            await ListOver(changes).AddAsync("a; \"b\" <c>", CancellationToken.None);

            Assert.Equal(["set a b c true"], changes.Writes);
        }
    }

    // Sad path
    // AC12 — the store fails
    public sealed class ScenarioTheStoreFails
    {
        private readonly CapturingLogger<TalkWordList> logger = new();

        private async Task<(TalkWordList List, RecordingTalkWordChanges Changes)> ListThatHasReadAsync()
        {
            var changes = new RecordingTalkWordChanges().With("banger", true);
            var list = ListOver(changes, logger);
            await ((ITalkWordList)list).ReadAsync(CancellationToken.None);
            changes.With("later", true).Failure = new InvalidOperationException("db down");
            return (list, changes);
        }

        [Fact]
        public async Task TheLastListReadIsUsed()
        {
            var (list, _) = await ListThatHasReadAsync();

            Assert.Equal(new TalkList<string>(Shipped.Append("banger")), await ((ITalkWordList)list).ReadAsync(CancellationToken.None));
        }

        [Fact]
        public async Task WithNoneReadTheShippedListIsUsed()
        {
            var list = ListOver(new RecordingTalkWordChanges { Failure = new InvalidOperationException("db down") });

            Assert.Equal(Shipped, await ((ITalkWordList)list).ReadAsync(CancellationToken.None));
        }

        [Fact]
        public async Task AWarningIsLogged()
        {
            var list = ListOver(new RecordingTalkWordChanges { Failure = new InvalidOperationException("db down") }, logger);

            await ((ITalkWordList)list).ReadAsync(CancellationToken.None);

            Assert.Single(logger.Warnings);
        }

        [Fact]
        public async Task TheOwnersReadDoesNotFallBack()
        {
            var (list, _) = await ListThatHasReadAsync();

            await Assert.ThrowsAsync<InvalidOperationException>(() => list.ReadAsync(CancellationToken.None));
        }

        [Fact]
        public async Task AnAddDoesNotFallBack()
        {
            var (list, _) = await ListThatHasReadAsync();

            await Assert.ThrowsAsync<InvalidOperationException>(() => list.AddAsync("banger2", CancellationToken.None));
        }

        [Fact]
        public async Task ARemoveDoesNotFallBack()
        {
            var (list, _) = await ListThatHasReadAsync();

            await Assert.ThrowsAsync<InvalidOperationException>(() => list.RemoveAsync("banger", CancellationToken.None));
        }
    }

    // The caller's own cancellation is not a store failure
    public sealed class ScenarioTheCallerCancels
    {
        [Fact]
        public async Task ItEscapesTheFallback()
        {
            using var cts = new CancellationTokenSource();
            await cts.CancelAsync();
            var changes = new RecordingTalkWordChanges { Failure = new OperationCanceledException(cts.Token) };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ((ITalkWordList)ListOver(changes)).ReadAsync(cts.Token));
        }
    }

    // A timeout in the store is a store failure, unlike the caller's own cancellation
    public sealed class ScenarioTheStoreTimesOut
    {
        private static RecordingTalkWordChanges TimingOut() =>
            new() { Failure = new OperationCanceledException("The store timed out.") };

        [Fact]
        public async Task TheLastListReadIsUsed()
        {
            var changes = new RecordingTalkWordChanges().With("banger", true);
            var list = (ITalkWordList)ListOver(changes);
            await list.ReadAsync(CancellationToken.None);
            changes.Failure = new OperationCanceledException("The store timed out.");

            Assert.Equal(new TalkList<string>(Shipped.Append("banger")), await list.ReadAsync(CancellationToken.None));
        }

        [Fact]
        public async Task WithNoneReadTheShippedListIsUsed() =>
            Assert.Equal(Shipped, await ((ITalkWordList)ListOver(TimingOut())).ReadAsync(CancellationToken.None));
    }

    // Wiring
    public sealed class ScenarioTheListIsRegistered
    {
        [Fact]
        public void TheEditorIsTheSameListTheTalkReads()
        {
            using var provider = new ServiceCollection().AddLogging().AddTalkRules().BuildServiceProvider();

            Assert.Same(provider.GetRequiredService<ITalkWordList>(), provider.GetRequiredService<ITalkWordEditor>());
        }

        [Fact]
        public void AStoreReplacedAfterAddTalkRulesWins()
        {
            var store = new RecordingTalkWordChanges();
            var services = new ServiceCollection().AddLogging().AddTalkRules();
            services.Replace(ServiceDescriptor.Singleton<ITalkWordChanges>(store));
            using var provider = services.BuildServiceProvider();

            Assert.Same(store, provider.GetRequiredService<ITalkWordChanges>());
        }

        [Fact]
        public void AStoreRegisteredBeforeAddTalkRulesWins()
        {
            var store = new RecordingTalkWordChanges();
            var services = new ServiceCollection().AddLogging();
            services.Replace(ServiceDescriptor.Singleton<ITalkWordChanges>(store));
            services.AddTalkRules();
            using var provider = services.BuildServiceProvider();

            Assert.Same(store, provider.GetRequiredService<ITalkWordChanges>());
        }
    }
}
