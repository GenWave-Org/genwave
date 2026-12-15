// STORY-810b — The next line sees the last one (SPEC F220.33 · PLAN T810b)
//
// F220.33: the snapshot's recent openers are the openers of the DJ's last accepted lines. An accepted on-air DJ line's utterance row is
// saved before the single-flight gate is released, so the render queued behind it reads that row. Real writer, real rule book, scripted model.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.Tts.Tests.Fakes;

public static class FeatureTheNextLineSeesTheLastOne
{
    const string Line = "Wednesday's been grinding along nicely, so here is a gentle one for the road.";
    const string Opener = "wednesdays been";

    /// <summary>An opener history that reads only the rows the utterance store has been handed, as the production one reads the table.</summary>
    sealed class StoreBackedOpeners(RecordingUtteranceStore store) : IOpenerHistory
    {
        public Task<UsualOpeners?> ReadUsualAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct) =>
            Task.FromResult<UsualOpeners?>(new UsualOpeners(new TalkList<string>(["oh gang"]), false));

        public Task<TalkList<string>?> ReadRecentAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct) =>
            Task.FromResult<TalkList<string>?>(new TalkList<string>(
                store.Recorded.Where(row => !row.Fallback).Select(row => TalkOpener.Of(row.Text)).OfType<string>().ToList()));
    }

    static async Task SlowSaveAsync()
    {
        for (var turn = 0; turn < 200; turn++)
            await Task.Yield();
    }

    static RulesSpecHarness Harness(ScriptedJudgingRule rule)
    {
        // A store that takes many scheduler turns to save: a render queued behind the gate gets in first unless the save is inside it.
        var store = new RecordingUtteranceStore { BeforeSave = SlowSaveAsync };
        return new RulesSpecHarness([Line], [rule], openerHistory: new StoreBackedOpeners(store), utterances: store);
    }

    // Two on-air DJ lines for one DJ at once; the second queues behind the first on the single-flight gate
    public sealed class ScenarioTwoConcurrentDjLines
    {
        [Fact]
        public async Task TheSecondSnapshotsRecentOpenersIncludeTheFirstLinesOpener()
        {
            var judge = new ScriptedJudgingRule("probe", "Probe", _ => null);
            var harness = Harness(judge);

            await Task.WhenAll(harness.WriteAsync(), harness.WriteAsync());

            Assert.Equal(2, judge.Judged.Count);
            Assert.DoesNotContain(Opener, judge.Judged[0].Openers?.Recent ?? new TalkList<string>([]));
            var second = Assert.IsType<TalkOpeners>(judge.Judged[1].Openers);
            Assert.Contains(Opener, second.Recent);
        }

        [Fact]
        public async Task EachAcceptedLineIsRecordedOnceAsRealCopy()
        {
            var harness = Harness(new ScriptedJudgingRule("probe", "Probe", _ => null));

            await Task.WhenAll(harness.WriteAsync(), harness.WriteAsync());

            Assert.Equal(2, harness.Utterances.Recorded.Count);
            Assert.All(harness.Utterances.Recorded, row => Assert.False(row.Fallback));
        }
    }

    // A line the rules reject twice falls back to the template
    public sealed class ScenarioARuleRejectedLine
    {
        [Fact]
        public async Task TheTemplateRowIsStillRecordedAsAFallback()
        {
            var harness = Harness(new ScriptedJudgingRule("always", "Always", _ => new RuleFlag("always", "Ask again.", "evidence")));

            await harness.WriteAsync();

            var row = Assert.Single(harness.Utterances.Recorded);
            Assert.True(row.Fallback);
        }
    }

    // A preview never airs
    public sealed class ScenarioAPreview
    {
        [Fact]
        public async Task NothingIsRecorded()
        {
            var harness = Harness(new ScriptedJudgingRule("probe", "Probe", _ => null));

            await harness.Writer.WritePreviewAsync(harness.Request, personaOverride: null, CancellationToken.None);

            Assert.Empty(harness.Utterances.Recorded);
        }
    }
}
