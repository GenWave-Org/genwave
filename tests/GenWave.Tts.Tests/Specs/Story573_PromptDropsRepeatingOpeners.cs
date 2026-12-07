// STORY-573 — Varied openers: the prompt leaves out the lines to copy (SPEC F220.31, amended 2026-12-07 · PLAN T807a)
//
// F220.31 amended 12-07: with the rule on, the DJ's own recent lines in the prompt leave out lines that open with a repeating
// unusual opener. With the rule off, or no repeat, the prompt is unchanged. Real writer, real rule book, scripted model.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureVariedOpenersPrompt
{
    const string Locked1 = "Monday's been grinding like a gearbox, so here is a gentle one.";
    const string Locked2 = "Monday's been rolling like a barrel, and this next one rolls too.";
    const string Other = "Something different for the afternoon, a slow burner from the vault.";
    const string Reply = "Coming up next a classic from the vault, a slow one for the long way home.";

    sealed class FakeOpenerHistory(params string[] recent) : IOpenerHistory
    {
        public Task<UsualOpeners?> ReadUsualAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct) =>
            Task.FromResult<UsualOpeners?>(new UsualOpeners(new TalkList<string>(["oh gang"]), false));

        public Task<TalkList<string>?> ReadRecentAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct) =>
            Task.FromResult<TalkList<string>?>(new TalkList<string>(recent));
    }

    /// <summary>The whole prompt the model is sent: the system part, where the shapers' notes sit, then the user part.</summary>
    static async Task<string> PromptAsync(string[] recentOpeners, bool variedOpenersOn)
    {
        var store = new RecordingUtteranceStore();
        var texts = new[] { Locked1, Other, Locked2 };
        for (var i = 0; i < texts.Length; i++)
        {
            store.Seeded.Add(new UtteranceEntry(
                i + 1, QuirkSpecHarness.PersonaId, null, UtteranceKind.Patter, "LeadIn",
                ShiftKey.Unscheduled(QuirkSpecHarness.PersonaId, new DateOnly(2026, 12, 7)), texts[i], false,
                DateTimeOffset.UtcNow.AddMinutes(-10 * (i + 1)), null));
        }

        var switches = new InMemoryTalkRuleSwitches();
        await switches.SetAsync(TalkOpeners.RuleId, TalkKinds.DjLine, variedOpenersOn, CancellationToken.None);
        var harness = new RulesSpecHarness(
            [Reply], [new RepeatPhrasesRule(new RepetitionCheck()), new VariedOpenersRule()],
            switches: switches, openerHistory: new FakeOpenerHistory(recentOpeners), utterances: store);
        await harness.WriteAsync();
        return Assert.Single(harness.SystemPrompts) + "\n" + Assert.Single(harness.UserPrompts);
    }

    // The prompt, switch on, an opener repeating
    public sealed class ScenarioTheDjIsLockedOnAnOpener
    {
        [Fact]
        public async Task TheLinesWithThatOpenerLeaveThePrompt()
        {
            var prompt = await PromptAsync(["mondays been", "mondays been", "mondays been", "mondays been"], variedOpenersOn: true);
            Assert.DoesNotContain("Monday's been", prompt, StringComparison.Ordinal);
            Assert.Contains(Other, prompt, StringComparison.Ordinal);
            Assert.Contains("Don't start with: mondays been", prompt, StringComparison.Ordinal);
        }

        [Fact]
        public async Task WithTheSwitchOffThePromptKeepsEveryLine()
        {
            var prompt = await PromptAsync(["mondays been", "mondays been", "mondays been", "mondays been"], variedOpenersOn: false);
            Assert.Contains(Locked1, prompt, StringComparison.Ordinal);
            Assert.Contains(Locked2, prompt, StringComparison.Ordinal);
            Assert.Contains(Other, prompt, StringComparison.Ordinal);
        }
    }

    // No repeat: the prompt is as it was
    public sealed class ScenarioNoOpenerRepeats
    {
        [Fact]
        public async Task ThePromptKeepsEveryLine()
        {
            var prompt = await PromptAsync(["mondays been", "so here", "next up", "ah well"], variedOpenersOn: true);
            Assert.Contains(Locked1, prompt, StringComparison.Ordinal);
            Assert.Contains(Locked2, prompt, StringComparison.Ordinal);
            Assert.Contains(Other, prompt, StringComparison.Ordinal);
        }
    }

    const string Tagline = "Every record is a footnote to another record.";
    const string MondayReply = "Monday's been a long one, so settle in for a classic from the vault tonight.";

    sealed class NoQuirks : IQuirkSelector
    {
        public Task<QuirkSelection> SelectAsync(
            long? personaId, PersonaCard? card, ShiftKey? shiftKey, bool spend, CancellationToken ct) =>
            Task.FromResult(QuirkSelection.None);
    }

    static UtteranceEntry Row(int n, string text) =>
        new(n, QuirkSpecHarness.PersonaId, null, UtteranceKind.Patter, "LeadIn",
            ShiftKey.Unscheduled(QuirkSpecHarness.PersonaId, new DateOnly(2026, 12, 7)), text, false,
            DateTimeOffset.UtcNow.AddMinutes(-10 * n), null);

    static async Task<InMemoryTalkRuleSwitches> OpenersSwitchOnAsync()
    {
        var switches = new InMemoryTalkRuleSwitches();
        await switches.SetAsync(TalkOpeners.RuleId, TalkKinds.DjLine, true, CancellationToken.None);
        return switches;
    }

    // F220.7: the hidden line still counts for every other rule
    public sealed class ScenarioTheHiddenLineHoldsAUsedUpTagline : IAsyncLifetime
    {
        readonly ScriptedJudgingRule judge = new("z-judge", "Zeta", _ => null);
        CatchphraseLimitsRule limits = null!;
        RulesSpecHarness harness = null!;
        string prompt = "";

        public async Task InitializeAsync()
        {
            var store = new RecordingUtteranceStore();
            store.Seeded.Add(Row(1, $"Monday's been grinding like a gearbox. {Tagline} Go on."));
            store.Seeded.Add(Row(2, Other));
            store.Seeded.Add(Row(3, Locked2));
            var card = QuirkSpecHarness.Card(["Sighs, often"], null) with { Tagline = Tagline };
            var cards = new FakePersonaCardByIdSource();
            cards.Add(QuirkSpecHarness.PersonaId, card);
            limits = new CatchphraseLimitsRule(new RepetitionCheck(), new NoQuirks(), new TaglineLedger(), cards);
            harness = new RulesSpecHarness(
                [$"{Tagline} Now the next one up from the vault.", Reply],
                [new RepeatPhrasesRule(new RepetitionCheck()), new VariedOpenersRule(), limits, judge], card,
                switches: await OpenersSwitchOnAsync(),
                openerHistory: new FakeOpenerHistory("mondays been", "mondays been", "mondays been", "mondays been"), utterances: store);
            await harness.WriteAsync();
            prompt = harness.SystemPrompts[0] + "\n" + harness.UserPrompts[0];
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheTaglineIsStillListedUnavailableInTheMemo()
        {
            var memo = judge.Judged[0].MemoOf(limits);
            Assert.NotNull(memo);
            Assert.Contains(Tagline, memo.Value.GetProperty("unavailable").EnumerateArray().Select(e => e.GetString()));
        }

        [Fact]
        public void AReplyUsingTheTaglineIsStillFlaggedByCatchphraseLimits() =>
            Assert.Contains(
                harness.CheckLog.Records[0].Verdicts,
                v => v.RuleId == CatchphraseLimitsMemo.RuleId && v.Flag is not null);

        [Fact]
        public void TheRecentLinesBlockStillLeavesOutTheMondayLines() =>
            Assert.DoesNotContain("Monday's been", prompt, StringComparison.Ordinal);
    }

    // The 12-07 incident: a DJ stuck on an opener
    public sealed class ScenarioTheReAskKeepsTheOpener
    {
        static async Task<(SegmentCopy Copy, RulesSpecHarness Harness)> RunAsync(ScriptedJudgingRule? other)
        {
            IReadOnlyList<ITalkRule> rules = other is null ? [new VariedOpenersRule()] : [new VariedOpenersRule(), other];
            var harness = new RulesSpecHarness(
                [MondayReply, MondayReply], rules, switches: await OpenersSwitchOnAsync(),
                openerHistory: new FakeOpenerHistory("mondays been", "mondays been", "mondays been", "mondays been"));
            return (await harness.WriteAsync(), harness);
        }

        [Fact]
        public async Task TheSecondAttemptIsAcceptedNotTemplate()
        {
            var (copy, harness) = await RunAsync(null);
            Assert.Equal(2, harness.UserPrompts.Count);
            Assert.Equal(MondayReply, copy.Text);
            Assert.Equal(TalkOutcome.ReAsked, harness.CheckLog.Records[0].Outcome);
            Assert.Equal(TalkOutcome.Accepted, harness.CheckLog.Records[1].Outcome);
        }

        [Fact]
        public async Task AnotherRuleFlaggingTheSecondAttemptStillEndsInTemplate()
        {
            var other = new ScriptedJudgingRule("z-other", "Zeta", snapshot => snapshot.Attempt == 2 ? new RuleFlag("no", "Change it.", "x") : null);
            var (copy, harness) = await RunAsync(other);
            Assert.NotEqual(MondayReply, copy.Text);
            Assert.NotEqual(TalkOutcome.Accepted, harness.CheckLog.Records[^1].Outcome);
        }
    }
}
