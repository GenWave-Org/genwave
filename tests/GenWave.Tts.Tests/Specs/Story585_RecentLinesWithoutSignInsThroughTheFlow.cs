// STORY-585 — Recent lines without sign-ins through the writer (SPEC F222.5, F222.6 · PLAN T837)
//
// The prompt the model is sent shows the DJ's recent lines without their sign-ins, and the writer reads at least ten rows on every render, a preview too.
// Real writer, real rule book, scripted model.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Memory;
using GenWave.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureRecentLinesWithoutSignInsThroughTheFlow
{
    const string Reply = "Coming up a slow burner from the vault, a good one for the long way home.";

    static UtteranceEntry Row(int n, string text) =>
        new(n, QuirkSpecHarness.PersonaId, null, UtteranceKind.Patter, "LeadIn",
            ShiftKey.Unscheduled(QuirkSpecHarness.PersonaId, new DateOnly(2026, 12, 17)), text, false,
            DateTimeOffset.UtcNow.AddMinutes(-10 * n), null);

    static RulesSpecHarness Harness(params string[] newestFirst)
    {
        var store = new RecordingUtteranceStore();
        store.Seeded.AddRange(newestFirst.Select((text, index) => Row(index + 1, text)));
        return new RulesSpecHarness([Reply], [new RepeatPhrasesRule(new RepetitionCheck())], utterances: store);
    }

    // F222.5
    public sealed class ScenarioTheDjSignedInOnTheirLastLine : IAsyncLifetime
    {
        RulesSpecHarness harness = null!;

        public async Task InitializeAsync()
        {
            harness = Harness("DJ Nova here, good morning. The next one is a slow burner.", "Plain follow-up from the vault.");
            await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void ThePromptShowsTheLineWithoutTheNameSentence() =>
            Assert.Contains("- The next one is a slow burner.", harness.SystemPrompts[0], StringComparison.Ordinal);

        [Fact]
        public void ThePromptNeverShowsTheDjsName() =>
            Assert.DoesNotContain("- DJ Nova here", harness.SystemPrompts[0], StringComparison.Ordinal);
    }

    // F222.6
    public sealed class ScenarioAnAirRenderReadsHistory : IAsyncLifetime
    {
        RulesSpecHarness harness = null!;

        public async Task InitializeAsync()
        {
            harness = Harness("One.", "Two.");
            await harness.WriteAsync();
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheStoreWasRead() => Assert.NotEmpty(harness.Utterances.RequestedTakes);

        [Fact]
        public void EveryReadTakesAtLeastTheRepetitionWindow() =>
            Assert.All(harness.Utterances.RequestedTakes, take => Assert.True(take >= LlmCopyWriter.RepetitionWindow));
    }

    // F222.6
    public sealed class ScenarioAPreviewReadsHistory : IAsyncLifetime
    {
        RulesSpecHarness harness = null!;

        public async Task InitializeAsync()
        {
            harness = Harness("One.", "Two.");
            await harness.Writer.WritePreviewAsync(harness.Request, personaOverride: null, CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheStoreWasRead() => Assert.NotEmpty(harness.Utterances.RequestedTakes);

        [Fact]
        public void EveryReadTakesAtLeastTheRepetitionWindow() =>
            Assert.All(harness.Utterances.RequestedTakes, take => Assert.True(take >= LlmCopyWriter.RepetitionWindow));
    }
}
