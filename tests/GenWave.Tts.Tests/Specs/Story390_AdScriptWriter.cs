// STORY-390 — The station writes its own ads (writer half: AC2/AC3 · F160.1/.2 · pending T400)

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.Tts.Tests.Fakes;
using GenWave.Ads;
using GenWave.Core.Abstractions;
using GenWave.Core.TalkRules;
using GenWave.TalkRules;
using Microsoft.Extensions.Logging.Abstractions;

public static class FeatureAdScriptWriter
{
    // ── Shared fixtures ─────────────────────────────────────────────────────

    static AdScriptWriteRequest Request(
        int spotSeconds = 30, string brand = "Cravin's Diner", string? premise = "A retro diner with a twist",
        string? tone = "warm and playful", int maxLineChars = 200, double toleranceRatio = 0.4,
        AudiencePosture posture = AudiencePosture.Everyone) =>
        new(brand, premise, tone, spotSeconds, posture, maxLineChars, toleranceRatio);

    /// <summary>The one constructor arg list in this file (mirrors Story326_BoothWritesForTwo's own
    /// BuildWriterWithRingAndLogger idiom) — every other builder below is expressed in terms of this.</summary>
    static (AdScriptWriter Writer, LlmCallRing Ring, CapturingLogger<AdScriptWriter> Logger) BuildWriterWithRingAndLogger(
        string endpoint, int timeoutSeconds = 5, IReadOnlyList<ITalkRule>? rules = null)
    {
        var ring = new LlmCallRing(new TestOptionsMonitor<LlmOptions>(new LlmOptions()));
        var logger = new CapturingLogger<AdScriptWriter>();
        var writer = new AdScriptWriter(
            new FakeHttpClientFactory(),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions
            {
                Endpoint = endpoint,
                Model = "test-model",
                TimeoutSeconds = timeoutSeconds,
            }),
            new LlmCallRecorder(ring, new LlmCallCauseCounters(TimeProvider.System)),
            new FakeDegradationModeReader(),
            logger,
            TimeProvider.System,
            new AdRulesFlow(
                new AdSnapshotSource(new AdRulesSpecHarness.HeuristicEstimator()),
                new TalkRuleBook(rules ?? [], new InMemoryTalkRuleSwitches(), new CapturingLogger<TalkRuleBook>()),
                new RecordingTalkCheckLog(), new RecordingStationEventSink(),
                new FakeStationIdentityProvider(new StationIdentity("station-1", "GenWave", "voice-station")),
                new FakeStationClockProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.FromHours(-6))),
                NullLogger<AdRulesFlow>.Instance));
        return (writer, ring, logger);
    }

    static AdScriptWriter BuildWriter(string endpoint) => BuildWriterWithRingAndLogger(endpoint).Writer;

    static string ExtractSystemPrompt(string body) => ExtractMessageContent(body, "system");

    static string ExtractUserContent(string body) => ExtractMessageContent(body, "user");

    static string ExtractMessageContent(string body, string role)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        foreach (var message in doc.RootElement.GetProperty("messages").EnumerateArray())
        {
            if (message.GetProperty("role").GetString() == role)
                return message.GetProperty("content").GetString() ?? "";
        }

        return "";
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioOneCompletionOneRecordedCall
    {
        [Fact]
        public async Task AGenerationRecordsOneAdScriptCallInTheRing()
        {
            // Given a draft that clears validation on the first attempt...
            await using var mock = await MockCompletionsServer.StartAsync();
            mock.ReplyContent = "ANNOUNCER: Cravin's Diner, open late. Call 555-0142.";
            var (writer, ring, _) = BuildWriterWithRingAndLogger(mock.BaseUri.ToString());

            // When the writer generates one spot...
            await writer.WriteAsync(Request(), CancellationToken.None);

            // Then LlmCallRing gains exactly one LlmCallKind.AdScript entry (F160.1).
            var record = Assert.Single(ring.Snapshot());
            Assert.Equal(LlmCallKind.AdScript, record.Kind);
        }

        [Fact]
        public async Task ThePromptCarriesTheSpotStructure()
        {
            // Given a 30s spot request...
            await using var mock = await MockCompletionsServer.StartAsync();
            mock.ReplyContent = "ANNOUNCER: Cravin's Diner, open late. Call 555-0142.";
            var writer = BuildWriter(mock.BaseUri.ToString());

            // When the writer generates one spot...
            await writer.WriteAsync(Request(spotSeconds: 30), CancellationToken.None);

            // Then the prompt carries the 30s template's own structure beats (SPEC F160.2).
            var systemPrompt = ExtractSystemPrompt(mock.Requests[0].Body);
            Assert.Contains("hook", systemPrompt, StringComparison.Ordinal);
            Assert.Contains("pitch", systemPrompt, StringComparison.Ordinal);
            Assert.Contains("tagline", systemPrompt, StringComparison.Ordinal);
            Assert.Contains("call-to-action", systemPrompt, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ThePromptCarriesTheBrief()
        {
            // Given a spot request naming a brand, premise, and tone...
            await using var mock = await MockCompletionsServer.StartAsync();
            mock.ReplyContent = "ANNOUNCER: Cravin's Diner, open late. Call 555-0142.";
            var writer = BuildWriter(mock.BaseUri.ToString());
            var request = Request(brand: "Cravin's Diner", premise: "A retro diner with a twist", tone: "warm and playful");

            // When the writer generates one spot...
            await writer.WriteAsync(request, CancellationToken.None);

            // Then the prompt carries the sampled brief's own brand/premise/tone (SPEC F160.2).
            var userContent = ExtractUserContent(mock.Requests[0].Body);
            Assert.Contains("Cravin's Diner", userContent, StringComparison.Ordinal);
            Assert.Contains("A retro diner with a twist", userContent, StringComparison.Ordinal);
            Assert.Contains("warm and playful", userContent, StringComparison.Ordinal);
        }
    }

    // ---------------------------------------------------------------------
    // SAD PATH — skip-only, no floor
    // ---------------------------------------------------------------------

    public sealed class ScenarioSkipOnlyNoTemplateFloor
    {
        [Fact]
        public async Task AFailedLlmProducesNoSpotAndNoCannedAd()
        {
            // Given a completions endpoint that refuses every request...
            await using var mock = await MockCompletionsServer.StartAsync(MockCompletionsMode.Fail);
            var writer = BuildWriter(mock.BaseUri.ToString());

            // When the writer generates one spot...
            var result = await writer.WriteAsync(Request(), CancellationToken.None);

            // Then nothing advances — no spot, and no canned/template fallback (F160.1): a transport
            // fault never carries a rule id, and is never re-asked.
            var failed = Assert.IsType<AdScriptWriteResult.Failed>(result);
            Assert.Null(failed.RuleId);
            Assert.Equal(1, mock.RequestCount);
        }
    }

    public sealed class ScenarioThePromptNamesRealVoicesNeverAPlaceholder
    {
        [Fact]
        public async Task TheSystemPromptSpellsTheExampleWithTheRealTags()
        {
            // gh-#696: "TAG: <line>" was copied verbatim by the reference model; the crosstalk shape
            // (real tag names inside the quoted example) is what survives a 3B model.
            await using var mock = await MockCompletionsServer.StartAsync();
            mock.ReplyContent = "ANNOUNCER: Cravin's Diner, open late. Call 555-0142.";
            var writer = BuildWriter(mock.BaseUri.ToString());

            await writer.WriteAsync(Request(), CancellationToken.None);

            var systemPrompt = ExtractSystemPrompt(mock.Requests[0].Body);
            Assert.Contains("\"ANNOUNCER: <line>\"", systemPrompt, StringComparison.Ordinal);
            Assert.Contains("\"VOICE1: <line>\"", systemPrompt, StringComparison.Ordinal);
            Assert.DoesNotContain("\"TAG:", systemPrompt, StringComparison.Ordinal);
            Assert.Contains("never a beat name", systemPrompt, StringComparison.Ordinal);
            Assert.Contains("ANNOUNCER MUST speak at least one line", systemPrompt, StringComparison.Ordinal);
        }
    }

    public sealed class ScenarioTheRawReplyIsNormalisedBeforeTheRules
    {
        // gh-#696: the reference model's shape quirks, each folded deterministically BEFORE the
        // fail-closed validator sees the script (the LLM path only — owner text stays verbatim).

        [Fact]
        public void AWellFormedScriptPassesThroughByteForByte()
        {
            const string script = "ANNOUNCER: Cravin's Diner, open late.\nVOICE1: Call 555-0142 today.";
            Assert.Equal(script, AdScriptWriter.ApplyLineAwareHygiene(script));
        }

        [Fact]
        public void WrappingQuotesAndTheLiteralTagPlaceholderFoldToTheAnnouncer()
        {
            // The demo's own first failure: every line wrapped in quotes, tagged with the prompt's literal TAG.
            var raw = "\"TAG: Imagine a personal chef at your beck and call.\"\n\"TAG: Book now: 555-0142\"";
            Assert.Equal(
                "ANNOUNCER: Imagine a personal chef at your beck and call.\nANNOUNCER: Book now: 555-0142",
                AdScriptWriter.ApplyLineAwareHygiene(raw));
        }

        [Fact]
        public void TagCaseSpacingApostrophesAndParentheticalsFold()
        {
            var raw = "Announcer: One.\nVOICE 1: Two.\nPRUETT'S: Three.\nLARRY (YELLING): Four.";
            Assert.Equal(
                "ANNOUNCER: One.\nVOICE1: Two.\nPRUETTS: Three.\nLARRY: Four.",
                AdScriptWriter.ApplyLineAwareHygiene(raw));
        }

        [Fact]
        public void ABeatLabelUsedAsTheSpeakerIsTheAnnouncer()
        {
            var raw = "HOOK: Tired of the same old lawn?\nTagline: Hushabye. Sleep through the mowing.\nCTA: Call 555-0142.";
            Assert.Equal(
                "ANNOUNCER: Tired of the same old lawn?\nANNOUNCER: Hushabye. Sleep through the mowing.\nANNOUNCER: Call 555-0142.",
                AdScriptWriter.ApplyLineAwareHygiene(raw));
        }

        [Fact]
        public void UntaggedLinesJoinThePreviousVoiceAndFillABareTag()
        {
            var raw = "ANNOUNCER:\nHello there.\nVOICE1: Hi.\nAnd welcome back.";
            Assert.Equal(
                "ANNOUNCER: Hello there.\nVOICE1: Hi. And welcome back.",
                AdScriptWriter.ApplyLineAwareHygiene(raw));
        }

        [Fact]
        public void TitlesDirectionsHeadersAndBulletsAreNotSpoken()
        {
            var raw = "Lumbago Larry's Discount Mattress Barn - 30 second spot\n# Script\n[Upbeat music]\n- ANNOUNCER: Final sale!\n(sound of a mattress)\n* VOICE1: Ninth year running.";
            Assert.Equal(
                "ANNOUNCER: Final sale!\nVOICE1: Ninth year running.",
                AdScriptWriter.ApplyLineAwareHygiene(raw));
        }

        [Fact]
        public void WhenNobodyIsTheAnnouncerTheLeadVoiceIs()
        {
            var raw = "NARRATOR: One.\nLARRY: Two.\nNARRATOR: Three.";
            Assert.Equal(
                "ANNOUNCER: One.\nLARRY: Two.\nANNOUNCER: Three.",
                AdScriptWriter.ApplyLineAwareHygiene(raw));
        }

        [Fact]
        public void AColonInsideProseIsNotATag()
        {
            // A colon more than 40 characters in is prose, never a tag — the line joins the previous voice.
            var raw = "ANNOUNCER: Everything must go.\nRemember this one thing about our store, folks: we never close.";
            Assert.Equal(
                "ANNOUNCER: Everything must go. Remember this one thing about our store, folks: we never close.",
                AdScriptWriter.ApplyLineAwareHygiene(raw));
        }

        [Fact]
        public void AStillEmptyTagIsDroppedAtTheFinalJoin()
        {
            // STORY-468/F201.1 supersedes the T400 posture this fact used to pin (a bare tag staying
            // visible for the validator to name): a line whose text is STILL empty once continuation-
            // joining has had its own chance to fill it is now dropped WHOLE, never surfaced as a bare
            // "TAG:" — the same drop AC5's hygiene-emptied "VOICE1: (laughs)" exercises, generalized to
            // a line that arrived with no text to begin with.
            Assert.Equal("ANNOUNCER: Hi.", AdScriptWriter.ApplyLineAwareHygiene("ANNOUNCER: Hi.\nVOICE1:"));
        }
    }

    public sealed class ScenarioEachAttemptHasItsOwnTimeoutBudget
    {
        [Fact]
        public async Task ASlowFirstDraftDoesNotStarveTheReask()
        {
            // gh-#696 (the first-contact finding): with ONE Llm:TimeoutSeconds budget shared across both
            // attempts, a first draft that spent most of it left the re-ask nothing — on the reference
            // station's CPU-bound 3B model that was 49 s of 90 s, so the re-ask timed out on every tick.
            // Given a 3-second budget, a backend that answers after 1.8 s, and a rule that flags
            // the first draft (a shared budget would leave the re-ask 1.2 s — a timeout)...
            await using var mock = await MockCompletionsServer.StartAsync();
            mock.ReplyContent = "ANNOUNCER: Cravin's Diner, open late. Call 555-0142.";
            mock.ServeDelayMs = 1800;
            var calls = 0;
            var flagsOnce = new ScriptedJudgingRule(
                "format", "Format",
                _ => Interlocked.Increment(ref calls) == 1 ? new RuleFlag("format", "Say a spoken line.", "no spoken text") : null,
                TalkKinds.Ad);
            var (writer, _, _) = BuildWriterWithRingAndLogger(mock.BaseUri.ToString(), timeoutSeconds: 3, rules: [flagsOnce]);

            // When the write runs...
            var result = await writer.WriteAsync(Request(), CancellationToken.None);

            // Then the re-ask completes inside ITS OWN budget — a success, two completions made.
            Assert.IsType<AdScriptWriteResult.Success>(result);
            Assert.Equal(2, mock.Requests.Count);
        }
    }
}
