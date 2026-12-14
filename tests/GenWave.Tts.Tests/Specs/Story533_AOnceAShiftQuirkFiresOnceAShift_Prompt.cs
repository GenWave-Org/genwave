// STORY-533 — A once-a-shift quirk fires once a shift (gh-#293 gh-#920 · SPEC F218 · PLAN T687)
//
// Spans four files; see tests/GenWave.Core.Tests/Specs/Story533_AOnceAShiftQuirkFiresOnceAShift_Card.cs for the map.

namespace GenWave.Tts.Tests.Specs;

using System.Globalization;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Memory;
using static GenWave.Tts.Tests.Fakes.QuirkSpecHarness;

public static class FeatureAOnceAShiftQuirkFiresOnceAShiftPrompt
{
    const string CappedQuirk = "Signs off with a bird fact";
    const string SecondCappedQuirk = "Counts the cars on the road";
    const string PlainQuirk = "Hums between songs";
    const string LandItPrefix = "This is your one";
    static readonly ShiftKey Shift = ShiftKey.Scheduled(PersonaId, DayOfWeek.Tuesday, 360, new DateOnly(2026, 11, 10));

    /// <summary>A ledger that reports a fixed count of earlier spends and records nothing.</summary>
    sealed class NoSpendLedger(int alreadySpent) : IQuirkSpendLedger
    {
        public Task<int> CountSpendsAsync(long personaId, string content, CancellationToken ct) => Task.FromResult(alreadySpent);

        public Task RecordSpendAsync(long personaId, string content, CancellationToken ct) => Task.CompletedTask;
    }

    static string PromptWith(PersonaCard card, int alreadySpent = 0) =>
        PromptFor(card, new QuirkSelector(new NoSpendLedger(alreadySpent), new Random(1)), Shift.ToString());

    static string[] Lines(string prompt) => prompt.Split('\n');

    static QuirkRule CappedOnce(string text) => new(text, MaxPerShift: 1, PerBreakChance: 1.0);

    /// <summary>
    /// The quirks block as the builder owns it, for the quirks the prompt actually shows (all capped
    /// here). Throws if the posted prompt does not carry exactly that block.
    /// </summary>
    static string PostedQuirksBlock(string prompt)
    {
        var quirksLine = Lines(prompt).FirstOrDefault(l => l.StartsWith("Quirks: ", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("No Quirks line in the prompt");
        var shown = quirksLine["Quirks: ".Length..].Split("; ");
        var block = string.Join('\n', LlmPromptBuilder.BuildQuirksBlock(shown, shown));
        return prompt.Contains(block, StringComparison.Ordinal)
            ? block
            : throw new InvalidOperationException("The posted prompt does not carry the builder's quirks block");
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    // AC5 (sad) — a card with no rules at all carries no annotation either
    public sealed class ScenarioNoRulesOnTheCard
    {
        readonly string prompt = PromptWith(Card(PlainQuirk));

        [Fact]
        public void ThePromptCarriesNoLandItLine() => Assert.DoesNotContain(LandItPrefix, prompt);
    }
}
