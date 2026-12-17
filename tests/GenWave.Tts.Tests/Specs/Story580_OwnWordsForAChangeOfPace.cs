// STORY-580 — Our own prompt stops handing out the phrase (SPEC F221.18 · PLAN T820)
//
// BDD specification — xUnit. Entry point: the real LlmCopyWriter (and the chat and ad writers) via the
// golden-prompt fixtures, with fakes only at the HTTP, store, clock and random edges.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core;
using GenWave.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureOwnWordsForAChangeOfPace
{
    static async Task<string> ExplorationLeadInPromptAsync() =>
        (await GoldenPromptFixtures.DjLinesAsync()).Single(p => p.Name == "djline-leadin-exploration").User;

    // AC1 — a track picked as a change of pace
    public sealed class ScenarioAChangeOfPacePick
    {
        [Fact]
        public async Task ThePromptAsksForTheDjsOwnWords() =>
            Assert.Contains("your own adventurous choice, in your own words", await ExplorationLeadInPromptAsync());
    }

    // Sad path
    // AC2 — the old example
    public sealed class ScenarioTheOldExample
    {
        [Fact]
        public async Task ItIsNotInThePrompt() =>
            Assert.DoesNotContain("something a little different", await ExplorationLeadInPromptAsync());
    }

    // Sad path
    // AC3 — no complaint about the pick
    public sealed class ScenarioNoComplaint
    {
        [Fact]
        public async Task ThePromptStillForbidsIt() =>
            Assert.Contains("never as a track you wouldn't have picked", await ExplorationLeadInPromptAsync());
    }

    // Sad path
    // AC4 — the golden prompts
    public sealed class ScenarioNoPromptSeedsAListedEntry
    {
        [Fact]
        public async Task NoGoldenPromptHoldsAShippedEntry()
        {
            var prompts = (await GoldenPromptFixtures.DjLinesAsync())
                .Append(await GoldenPromptFixtures.ChatAsync())
                .Append(await GoldenPromptFixtures.AdAsync());

            var seeded = prompts
                .SelectMany(p => new[] { (Where: $"{p.Name}.system", Text: p.System), (Where: $"{p.Name}.user", Text: p.User) })
                .SelectMany(p => ShippedTalkWords.Entries
                    .Where(entry => WordTokens.ContainsPhrase(p.Text, entry))
                    .Select(entry => $"{p.Where} holds \"{entry}\""));

            Assert.Equal("", string.Join(", ", seeded));
        }
    }
}
