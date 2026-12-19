// STORY-584 — Sign-in spacing through the DJ-line flow (SPEC F222.3 · PLAN T835, T836)
//
// A DJ with no personality text is offered no recent-lines block, yet shaping and judging still decide a sign-in from the same rows.
// Real writer, real rule book, scripted model.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureSignInSpacingThroughTheFlow
{
    const string SignedIn = "DJ Nova here, good morning to you all.";
    const string Plain = "Here is another gentle one from the vault.";
    const string SigningReply = "DJ Nova here with the next one, a slow burner from the vault tonight.";
    const string CleanReply = "Coming up a slow burner from the vault, a good one for the long way home.";

    static UtteranceEntry Row(int n, string text) =>
        new(n, QuirkSpecHarness.PersonaId, null, UtteranceKind.Patter, "LeadIn",
            ShiftKey.Unscheduled(QuirkSpecHarness.PersonaId, new DateOnly(2026, 12, 17)), text, false,
            DateTimeOffset.UtcNow.AddMinutes(-10 * n), null);

    /// <summary>The DJ signed in two lines ago (the plain row is newer), so the next sign-in is not due.</summary>
    static RecordingUtteranceStore SignedInTwoLinesAgo()
    {
        var store = new RecordingUtteranceStore();
        store.Seeded.Add(Row(2, SignedIn));
        store.Seeded.Add(Row(1, Plain));
        return store;
    }

    static async Task<RulesSpecHarness> WrittenAsync(PersonaCard card)
    {
        var harness = new RulesSpecHarness([SigningReply, CleanReply], [new SignInSpacingRule(), new RepeatPhrasesRule(new RepetitionCheck())], card, utterances: SignedInTwoLinesAgo());
        await harness.WriteAsync();
        return harness;
    }

    // F222.3 — the DJ has no personality text
    public sealed class ScenarioABareDjSignedInTwoLinesAgo : IAsyncLifetime
    {
        RulesSpecHarness harness = null!;

        public async Task InitializeAsync() => harness = await WrittenAsync(RulesSpecHarness.BareCard());

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheFirstPromptAsksToLeaveTheNameOut() =>
            Assert.Contains("Don't say your name", harness.SystemPrompts[0] + "\n" + harness.UserPrompts[0], StringComparison.Ordinal);

        [Fact]
        public void ASigningFirstTryIsFlaggedAndAskedAgain() => Assert.Equal(2, harness.UserPrompts.Count);

        [Fact]
        public void TheRecentLinesBlockIsStillAbsent() =>
            Assert.DoesNotContain(LlmPromptBuilder.RecentLinesHeading, harness.SystemPrompts[0] + "\n" + harness.UserPrompts[0], StringComparison.Ordinal);
    }

    // F222.3 — the same DJ with personality text: block and note both present
    public sealed class ScenarioADjWithPersonalityTextSignedInTwoLinesAgo : IAsyncLifetime
    {
        RulesSpecHarness harness = null!;

        public async Task InitializeAsync() => harness = await WrittenAsync(QuirkSpecHarness.Card([], null));

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheRecentLinesBlockIsPresent() =>
            Assert.Contains(LlmPromptBuilder.RecentLinesHeading, harness.SystemPrompts[0] + "\n" + harness.UserPrompts[0], StringComparison.Ordinal);

        [Fact]
        public void ASigningFirstTryIsFlaggedAndAskedAgain() => Assert.Equal(2, harness.UserPrompts.Count);
    }
}
