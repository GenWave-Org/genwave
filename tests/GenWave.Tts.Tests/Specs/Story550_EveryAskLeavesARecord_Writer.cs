// STORY-550 — Every ask leaves a record, the writer half (gh-#1001 · SPEC F218.44 · PLAN T736)
//
// BDD specification — xUnit. LlmCopyWriter settles the offer from RecordAsync: AC2 (the recorded line settles it with the
// utterance id) and AC7 (a template fallback leaves it unused). The planner's own settle rules are Memory.Tests Story550.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.Tts.Tests.Fakes;

public static class FeatureEveryAskLeavesARecordWriter
{
    // The store down (sad path): the break still airs its line
    public sealed class ScenarioAFailingStoreNeverLosesTheBreak : IAsyncLifetime
    {
        // Given a callback store that throws
        readonly CallbackSpecHarness h = new(storeThrows: true);
        SegmentCopy copy = new("", false);

        public async Task InitializeAsync() =>
            copy = await h.Writer.WriteAsync(CallbackSpecHarness.RecordableRequest(SegmentKind.LeadIn), CancellationToken.None);

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheModelLineAirs() => Assert.Equal("Coming up next a classic from the vault.", copy.Text);

        [Fact]
        public void NoAskReachedThePrompt() => Assert.DoesNotContain(LlmPromptBuilder.CallbackAskLabel, h.Prompts);
    }
}
