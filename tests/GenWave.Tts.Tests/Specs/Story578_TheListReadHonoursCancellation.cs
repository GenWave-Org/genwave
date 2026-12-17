// STORY-578 AC14 — the caller's own cancellation during the list read is not "no list" (SPEC F221.13 · PLAN T821)
//
// BDD specification — xUnit. A cancelled caller stops the talk; only a failed read becomes a Warning and no list.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Tts.Tests.Fakes;

public static class FeatureTheListReadHonoursCancellation
{
    // Sad path
    public sealed class ScenarioTheCallerCancelsDuringTheRead : IAsyncLifetime
    {
        readonly CancellationTokenSource caller = new();
        RulesSpecHarness harness = null!;
        Exception? escaped;

        public async Task InitializeAsync()
        {
            harness = new RulesSpecHarness(
                ["Here is something warm to keep the evening moving along nicely tonight."], [], wordList: new CancellingTalkWordList(caller));
            escaped = await Record.ExceptionAsync(() => harness.Writer.WriteAsync(harness.Request, caller.Token));
        }

        public Task DisposeAsync()
        {
            caller.Dispose();
            return Task.CompletedTask;
        }

        [Fact]
        public void TheCancellationEscapesTheWriter() => Assert.IsAssignableFrom<OperationCanceledException>(escaped);

        [Fact]
        public void TheModelIsNeverAsked() => Assert.Empty(harness.UserPrompts);

        [Fact]
        public void NoWarningIsLogged() => Assert.Empty(harness.FlowLog.Warnings);
    }
}
