// gh-#693 — a brief's structure hint was stored and shown but never reached the ad writer. The worker
// now passes it through, and the LLM's user content carries it as a "Structure:" line.

namespace GenWave.Ads.Tests.Specs;

using GenWave.Ads.Tests.Support;

public static class Gh693FeatureTheBriefsStructureReachesTheWriter
{
    static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    static async Task<string> FirstLlmBodyAfterOneTickAsync(string? structure)
    {
        var harness = AdSpotWorkerHarness.Build(Now, new Dictionary<string, string?> { ["Station:Ads:TargetCount"] = "1" });
        harness.Briefs.AddEnabled("Cravin's Diner", premise: "A retro diner with a twist", tone: "warm", structure: structure);
        await harness.Worker.TickOnceAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        return harness.LlmHandler.RequestBodies.First();
    }

    public sealed class ScenarioTheBriefCarriesAHint
    {
        [Fact]
        public async Task TheWritersPromptCarriesIt() =>
            Assert.Contains("Structure: two-voice testimonial", await FirstLlmBodyAfterOneTickAsync("two-voice testimonial"));
    }

    public sealed class ScenarioTheBriefCarriesNoHint
    {
        [Fact]
        public async Task TheWritersPromptHasNoStructureLine() =>
            Assert.DoesNotContain("Structure:", await FirstLlmBodyAfterOneTickAsync(null));
    }
}
