// STORY-570 — One flow for flagged talk, the ad spot (SPEC F220.10–.16, .29 · PLAN T802)
//
// Entry point: AdScriptWriter.WriteAsync in rules mode, with a scripted LLM, the real ad snapshot source and a real rule book of
// scripted rules that cover ads (plus the real phone-number rule for the phone question). The facts live here, beside the writer's
// harness, because GenWave.Ads.Tests has no rule book to run; they moved from the pending file in GenWave.Ads.Tests.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.Core.Events;
using GenWave.Core.TalkRules;
using GenWave.TalkRules;
using GenWave.Tts.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

public static class FeatureFlaggedAdsFail
{
    const string Clean = AdRulesSpecHarness.Clean;
    const string CleanAgain = AdRulesSpecHarness.CleanAgain;

    static RuleFlag? Never(TalkSnapshot snapshot) => null;

    static RuleFlag? Always(string ask, TalkSnapshot snapshot) => new("flagged", ask, "evidence");

    static RuleFlag? FirstAttemptOnly(string ask, TalkSnapshot snapshot) =>
        snapshot.Attempt == 1 ? new RuleFlag("flagged", ask, "evidence") : null;

    static ScriptedJudgingRule Judge(string id, string name, Func<TalkSnapshot, RuleFlag?> judge) => new(id, name, judge, TalkKinds.Ad);

    /// <summary>A recording rule that notes how many rows the check log held when it was told of an accepted ad.</summary>
    public sealed class RowCountingRecorder(RecordingTalkCheckLog log) : IRecordingTalkRule
    {
        public List<int> RowsWhenTold { get; } = [];

        public string Id => "z-recorder";

        public TalkKinds CanCover => TalkKinds.Ad;

        public TalkKinds OnByDefault => TalkKinds.Ad;

        public TalkRuleDescription Describe() => new("Zeta recorder", "-", "-", "-");

        public ValueTask AcceptedAsync(TalkSnapshot accepted, CancellationToken ct)
        {
            RowsWhenTold.Add(log.Records.Count);
            return ValueTask.CompletedTask;
        }
    }

    // AC5 — an ad still flagged by two rules after the re-ask
    public sealed class ScenarioAnAdIsStillFlagged : IAsyncLifetime
    {
        AdRulesSpecHarness harness = null!;
        AdScriptWriteResult result = null!;

        public async Task InitializeAsync()
        {
            harness = new AdRulesSpecHarness(
                [Clean, CleanAgain],
                [Judge("b-rule", "Bravo rule", s => Always("Ask B.", s)), Judge("a-rule", "Alpha rule", s => Always("Ask A.", s))]);
            result = await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheSpotIsStillFlagged() => Assert.IsType<AdScriptWriteResult.StillFlagged>(result);

        [Fact]
        public void TheReasonNamesEveryFlaggedRule() => Assert.Equal(
            "the re-ask was flagged again (Alpha rule, Bravo rule)", Assert.IsType<AdScriptWriteResult.StillFlagged>(result).Reason);

        [Fact]
        public void OnlyOneReAskWasMade() => Assert.Equal(2, harness.UserPrompts.Count);

        [Fact]
        public void TheFailureIsCountedUnderTheRuleFlaggedCause() =>
            Assert.Equal(LlmCallCause.RuleFlagged, Assert.Single(harness.Ring.Snapshot(), call => call.Outcome == LlmCallOutcome.Rejected).Cause);

        [Fact]
        public void TheRowsAreReAskedThenFailed() =>
            Assert.Equal([TalkOutcome.ReAsked, TalkOutcome.Failed], harness.CheckLog.Records.Select(r => r.Outcome));
    }

    // AC2 — an ad two rules flag, then a clean re-ask
    public sealed class ScenarioAnAdTwoRulesFlag : IAsyncLifetime
    {
        const string AskA = "Ask from the a rule.";
        const string AskB = "Ask from the b rule.";
        AdRulesSpecHarness harness = null!;
        AdScriptWriteResult result = null!;

        public async Task InitializeAsync()
        {
            harness = new AdRulesSpecHarness(
                [Clean, CleanAgain],
                [Judge("b-rule", "Bravo rule", s => FirstAttemptOnly(AskB, s)), Judge("a-rule", "Alpha rule", s => FirstAttemptOnly(AskA, s))]);
            result = await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheReAskListsBothAsks() =>
            Assert.Equal(LlmPromptBuilder.BuildRuleReAsk(harness.UserPrompts[0], [AskA, AskB]), harness.UserPrompts[1]);

        [Fact]
        public void ExactlyOneMoreLlmCallIsMade() => Assert.Equal(2, harness.UserPrompts.Count);

        [Fact]
        public void TheReAskIsAccepted() => Assert.Equal(CleanAgain, AdRulesSpecHarness.AiredOf(result));

        [Fact]
        public void EveryAttemptWritesARulesRow() =>
            Assert.Equal([TalkCheckMode.Rules, TalkCheckMode.Rules], harness.CheckLog.Records.Select(r => r.Mode));

        [Fact]
        public void TheRowsAreReAskedThenAccepted() =>
            Assert.Equal([TalkOutcome.ReAsked, TalkOutcome.Accepted], harness.CheckLog.Records.Select(r => r.Outcome));

        [Fact]
        public void TheFlaggedCallIsCountedUnderTheRuleFlaggedCause() =>
            Assert.Contains(harness.Counters.Snapshot(), c => c.Cause == LlmCallCause.RuleFlagged);
    }

    // F220.12 — a clean ad airs as cleaned, and the phone rewrite is not applied (a wrong number is the phone rule's to flag)
    public sealed class ScenarioACleanAd : IAsyncLifetime
    {
        readonly AdRulesSpecHarness harness = new([AdRulesSpecHarness.WrongPhone], [Judge("a-rule", "Alpha rule", Never)]);
        AdScriptWriteResult result = null!;

        public async Task InitializeAsync() => result = await harness.WriteAsync();

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheAiredTextIsTheCleanedTextWithNoPhoneRewrite() =>
            Assert.Equal(AdRulesSpecHarness.WrongPhone, AdRulesSpecHarness.AiredOf(result));

        [Fact]
        public void TheModelIsAskedOnce() => Assert.Single(harness.UserPrompts);

        [Fact]
        public void TheRowIsAccepted() => Assert.Equal(TalkOutcome.Accepted, Assert.Single(harness.CheckLog.Records).Outcome);
    }

    // F220.15, F220.9 — the recorders hear of an accepted ad, and its row is written after them
    public sealed class ScenarioAnAcceptedAdIsRecorded : IAsyncLifetime
    {
        readonly AdRulesSpecHarness harness;
        readonly RowCountingRecorder recorder;

        public ScenarioAnAcceptedAdIsRecorded()
        {
            // The recorder reads the harness's own log, so the harness is built first and the recorder second via a shared log.
            var log = new RecordingTalkCheckLog();
            recorder = new RowCountingRecorder(log);
            harness = new AdRulesSpecHarness([Clean], [recorder], checkLog: log);
        }

        public async Task InitializeAsync() => await harness.WriteAsync();

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheRecorderIsToldOnceBeforeTheRowIsWritten() => Assert.Equal([0], recorder.RowsWhenTold);

        [Fact]
        public void TheAcceptedRowIsWrittenAfterwards() =>
            Assert.Equal(TalkOutcome.Accepted, Assert.Single(harness.CheckLog.Records).Outcome);
    }

    // F220.15 — a rejected ad is never recorded
    public sealed class ScenarioARejectedAdIsNotRecorded : IAsyncLifetime
    {
        readonly RecordingTalkCheckLog log = new();
        RowCountingRecorder recorder = null!;

        public async Task InitializeAsync()
        {
            recorder = new RowCountingRecorder(log);
            await new AdRulesSpecHarness(
                [Clean, CleanAgain], [Judge("a-rule", "Alpha rule", s => Always("Ask.", s)), recorder], checkLog: log).WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheRecorderIsNeverTold() => Assert.Empty(recorder.RowsWhenTold);
    }

    // F220.11 — a reply that fails the fixed shape checks fails the spot: no rule runs and nothing is re-asked
    public sealed class ScenarioTheCleanUpFails : IAsyncLifetime
    {
        readonly ScriptedJudgingRule judge = Judge("a-rule", "Alpha rule", s => Always("Ask.", s));
        AdRulesSpecHarness harness = null!;
        AdScriptWriteResult result = null!;

        public async Task InitializeAsync()
        {
            // One line over the 200-character per-line budget: the hygiene keeps it and the format rule refuses it.
            harness = new AdRulesSpecHarness(["ANNOUNCER: " + string.Join(' ', Enumerable.Repeat("pie", 80)), Clean], [judge]);
            result = await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheSpotIsFailedWithTheFormatRule() =>
            Assert.Equal("format", Assert.IsType<AdScriptWriteResult.Failed>(result).RuleId);

        [Fact]
        public void NoRuleRuns() => Assert.Empty(judge.Judged);

        [Fact]
        public void NothingIsReAsked() => Assert.Single(harness.UserPrompts);

        [Fact]
        public void TheAttemptIsStillRecorded() => Assert.Equal(TalkOutcome.Failed, Assert.Single(harness.CheckLog.Records).Outcome);
    }

    // F220.16 — the booth rows: one per flagging rule, naming the sponsor, saying "ad", re-asked then failed
    public sealed class ScenarioTheBoothRowsForAFailedAd : IAsyncLifetime
    {
        AdRulesSpecHarness harness = null!;

        public async Task InitializeAsync()
        {
            harness = new AdRulesSpecHarness([Clean, CleanAgain], [Judge("a-rule", "Alpha rule", s => Always("Ask.", s))]);
            await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheRowsAreReAskedThenFailed() =>
            Assert.Equal([RuleFlagOutcome.ReAsked, RuleFlagOutcome.Failed], harness.Events.Events.OfType<RuleFlagged>().Select(f => f.Outcome));

        [Fact]
        public void TheRowsSayAd() => Assert.All(harness.Events.Events.OfType<RuleFlagged>(), f => Assert.Equal(RuleFlagTalk.Ad, f.Talk));

        [Fact]
        public void TheRowsNameTheSponsorAndNoPersona() =>
            Assert.All(harness.Events.Events.OfType<RuleFlagged>(), f => Assert.Equal((null, AdRulesSpecHarness.SponsorName), (f.PersonaId, f.Speaker)));
    }

    // The phone question: the legacy phone rewrite is gone in rules mode, so the phone-number rule (on by default for ads) catches a wrong number
    public sealed class ScenarioAWrongPhoneNumber : IAsyncLifetime
    {
        AdRulesSpecHarness harness = null!;
        AdScriptWriteResult result = null!;

        public async Task InitializeAsync()
        {
            harness = new AdRulesSpecHarness([AdRulesSpecHarness.WrongPhone, CleanAgain], [new PhoneNumberRule()]);
            result = await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ThePhoneRuleIsOnByDefaultForAds() => Assert.True(new PhoneNumberRule().OnByDefault.HasFlag(TalkKinds.Ad));

        [Fact]
        public void TheFirstAttemptIsFlaggedByThePhoneRule() =>
            Assert.NotNull(Assert.Single(harness.CheckLog.Records[0].Verdicts, v => v.RuleId == "phone-number" && v.SwitchedOn).Flag);

        [Fact]
        public void TheReAskCarriesThePhoneRulesAsk() =>
            Assert.Contains("Say only the sponsor's phone number, 222-0100", harness.UserPrompts[1], StringComparison.Ordinal);

        [Fact]
        public void TheCleanReplyAirs() => Assert.Equal(CleanAgain, AdRulesSpecHarness.AiredOf(result));
    }

    // T804a (F220.9) — an ad's recorder that throws reaches the booth, naming the sponsor and no persona
    public sealed class ScenarioAnAdRecorderThrows : IAsyncLifetime
    {
        RuleBroken broken = null!;

        public async Task InitializeAsync()
        {
            var harness = new AdRulesSpecHarness(
                [Clean], [new ScriptedShapingRule("b-recorder", "Bravo recorder", recordThrows: true, covers: TalkKinds.Ad)]);
            await harness.WriteAsync();
            broken = harness.Events.Events.OfType<RuleBroken>().Single();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheBrokenEventSaysRecord() => Assert.Equal(RuleBrokenStep.Record, broken.Step);

        [Fact]
        public void TheBrokenEventSaysAd() => Assert.Equal(RuleFlagTalk.Ad, broken.Talk);

        [Fact]
        public void TheBrokenEventHasNoPersona() => Assert.Null(broken.PersonaId);

        [Fact]
        public void TheBrokenEventNamesTheSponsor() => Assert.Equal(AdRulesSpecHarness.SponsorName, broken.Speaker);
    }

    /// <summary>A flow that refuses every reply on shape, so the writer's own bounding and cause mapping can be read off the result.</summary>
    sealed class ShapeRefusingFlow(string ruleId, string reason) : IAdRulesFlow
    {
        public Task<AdRulesResult> RunAsync(AdScriptWriteRequest request, string userPrompt, AdRulesCalls calls, CancellationToken ct) =>
            Task.FromResult<AdRulesResult>(new AdRulesResult.ShapeRefused("raw", ruleId, reason));

        public ValueTask AcceptedAsync(AdRulesAccepted accepted, CancellationToken ct) => ValueTask.CompletedTask;
    }

    static async Task<(AdScriptWriteResult.Failed Failed, LlmCallRing Ring)> RefuseOnShapeAsync(string ruleId, string reason)
    {
        var ring = new LlmCallRing(new TestOptionsMonitor<LlmOptions>(new LlmOptions()));
        var writer = new AdScriptWriter(
            QuirkSpecHarness.ScriptedHttp([], [], []),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions { Endpoint = "http://fake-llm.local", Model = "m", TimeoutSeconds = 5 }),
            new LlmCallRecorder(ring, new LlmCallCauseCounters(TimeProvider.System)),
            new FakeDegradationModeReader(),
            NullLogger<AdScriptWriter>.Instance,
            TimeProvider.System,
            new ShapeRefusingFlow(ruleId, reason));
        var result = await writer.WriteAsync(AdRulesSpecHarness.Request(), CancellationToken.None);
        return (Assert.IsType<AdScriptWriteResult.Failed>(result), ring);
    }

    // The writer bounds an untrusted shape reason before it reaches the result and the ring (CWE-117)
    public sealed class ScenarioAnOverLongShapeReason
    {
        [Fact]
        public async Task TheFailedReasonIsBoundedAndHasNoControlCharacters()
        {
            var reason = string.Concat(Enumerable.Repeat("bad\r\nline\t", 50));
            Assert.True(reason.Length >= 500);

            var (failed, ring) = await RefuseOnShapeAsync("format", reason);

            Assert.True(failed.Reason.Length < 200);
            Assert.DoesNotContain(failed.Reason, char.IsControl);
            Assert.All(ring.Snapshot(), call => Assert.DoesNotContain(call.StatusDetail ?? string.Empty, char.IsControl));
        }
    }

    // Each shape rule id maps to its own ring cause; an unknown id falls back to the generic truth-gate bucket
    public sealed class ScenarioTheRuleIdMapsToItsOwnCause
    {
        [Theory]
        [InlineData("format", LlmCallCause.MalformedResponse)]
        [InlineData("stage_direction", LlmCallCause.MalformedResponse)]
        [InlineData("duration", LlmCallCause.OverLength)]
        [InlineData("brand_collision", LlmCallCause.TruthGateReject)]
        [InlineData("phone_shape", LlmCallCause.TruthGateReject)]
        [InlineData("audience_posture", LlmCallCause.TruthGateReject)]
        [InlineData("some_future_rule", LlmCallCause.TruthGateReject)]
        public async Task TheRingCauseIsHonestPerRule(string ruleId, LlmCallCause expected)
        {
            var (failed, ring) = await RefuseOnShapeAsync(ruleId, "refused");

            Assert.Equal(ruleId, failed.RuleId);
            Assert.Equal(expected, failed.Cause);
            Assert.Equal(expected, Assert.Single(ring.Snapshot()).Cause);
        }
    }
}
