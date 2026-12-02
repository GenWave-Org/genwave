// gh-#691 — the brief suggester: one completion → one premise + tone, recorded under its own call lane.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Tts.Tests.Fakes;

public static class FeatureAdBriefSuggester
{
    static AdBriefSuggestRequest Request(params string[] used) =>
        new("Cravin's Diner", "A 24-hour diner by the harbour.", "Always open.", "Warm", used);

    static (AdBriefSuggester Suggester, LlmCallRing Ring) Build(string? endpoint)
    {
        var ring = new LlmCallRing(new TestOptionsMonitor<LlmOptions>(new LlmOptions()));
        var suggester = new AdBriefSuggester(
            new FakeHttpClientFactory(),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions { Endpoint = endpoint ?? "", Model = "test-model", TimeoutSeconds = 5 }),
            new LlmCallRecorder(ring, new LlmCallCauseCounters(TimeProvider.System)),
            new FakeDegradationModeReader(),
            new CapturingLogger<AdBriefSuggester>(),
            TimeProvider.System);
        return (suggester, ring);
    }

    public sealed class ScenarioOneCompletionOneSuggestion
    {
        [Fact]
        public async Task ASuggestionIsRecordedUnderTheAdBriefLane()
        {
            await using var mock = await MockCompletionsServer.StartAsync();
            mock.ReplyContent = "PREMISE: The griddle is still hot at 3 a.m.\nTONE: Sleepy and warm";
            var (suggester, ring) = Build(mock.BaseUri.ToString());

            var result = await suggester.SuggestAsync(Request(), CancellationToken.None);

            var suggested = Assert.IsType<AdBriefSuggestResult.Suggested>(result);
            Assert.Equal("The griddle is still hot at 3 a.m.", suggested.Premise);
            Assert.Equal("Sleepy and warm", suggested.Tone);
            var record = Assert.Single(ring.Snapshot());
            Assert.Equal(LlmCallKind.AdBrief, record.Kind);
            Assert.Equal(LlmCallOutcome.Ok, record.Outcome);
        }

        [Fact]
        public async Task AReplyWithNoPremiseFailsAndIsRecordedAsRejected()
        {
            await using var mock = await MockCompletionsServer.StartAsync();
            mock.ReplyContent = "Sure! Here's a fun idea for the diner.";
            var (suggester, ring) = Build(mock.BaseUri.ToString());

            var result = await suggester.SuggestAsync(Request(), CancellationToken.None);

            var failed = Assert.IsType<AdBriefSuggestResult.Failed>(result);
            Assert.False(failed.NoModel);
            Assert.Equal(LlmCallOutcome.Rejected, Assert.Single(ring.Snapshot()).Outcome);
        }

        [Fact]
        public async Task WithNoEndpointNothingIsAttempted()
        {
            var (suggester, ring) = Build(endpoint: null);

            var result = await suggester.SuggestAsync(Request(), CancellationToken.None);

            Assert.True(Assert.IsType<AdBriefSuggestResult.Failed>(result).NoModel);
            Assert.Empty(ring.Snapshot());
        }
    }

    public sealed class ScenarioThePrompt
    {
        [Fact]
        public void ItCarriesTheSponsorAndItsExistingAngles()
        {
            var prompt = AdBriefSuggester.BuildUserPrompt(Request("Breakfast all day", "Pie at midnight"));

            Assert.Contains("Sponsor: Cravin's Diner", prompt, StringComparison.Ordinal);
            Assert.Contains("About them: A 24-hour diner by the harbour.", prompt, StringComparison.Ordinal);
            Assert.Contains("- Breakfast all day", prompt, StringComparison.Ordinal);
            Assert.Contains("- Pie at midnight", prompt, StringComparison.Ordinal);
        }

        [Fact]
        public void WithNoAnglesItDoesNotAskForADifferentOne() =>
            Assert.DoesNotContain("already have", AdBriefSuggester.BuildUserPrompt(Request()), StringComparison.Ordinal);
    }

    public sealed class ScenarioReadingTheReply
    {
        [Theory]
        [InlineData("PREMISE: A cozy booth.\nTONE: Warm", "A cozy booth.", "Warm")]
        [InlineData("**Premise:** A cozy booth.\n**Tone:** Warm and dry.", "A cozy booth.", "Warm and dry")]
        [InlineData("- PREMISE: \"A cozy booth.\"", "A cozy booth.", null)]
        public void LabelsAreReadInAnyCaseAndDressing(string raw, string premise, string? tone)
        {
            var parsed = AdBriefSuggester.Parse(raw);

            Assert.NotNull(parsed);
            Assert.Equal(premise, parsed.Premise);
            Assert.Equal(tone, parsed.Tone);
        }

        [Fact]
        public void ALongPremiseIsCutAtAWord()
        {
            var parsed = AdBriefSuggester.Parse("PREMISE: " + string.Join(' ', Enumerable.Repeat("toast", 100)));

            Assert.NotNull(parsed);
            Assert.True(parsed.Premise.Length <= AdBriefSuggester.MaxPremiseChars + 1);
            Assert.EndsWith("toast…", parsed.Premise, StringComparison.Ordinal);
        }

        [Fact]
        public void AnOverlongToneIsDropped()
        {
            var parsed = AdBriefSuggester.Parse("PREMISE: A booth.\nTONE: " + new string('x', AdBriefSuggester.MaxToneChars + 1));

            Assert.NotNull(parsed);
            Assert.Null(parsed.Tone);
        }
    }
}
