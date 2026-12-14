// STORY-466 — The example phone never airs (gh-#701 · SPEC F199 · PLAN T549 T550)
//
// BDD specification — xUnit. AC1/AC2 (T549) live here; AC3–AC5 (the phone rewrite) went with the rewrite, and the
// phone-number rule judges a stray number now. AC6 needs the real GenWave.Ads.AdScriptValidator — GenWave.Tts.Tests does not (and must not)
// reference GenWave.Ads — so it lives in
// tests/GenWave.Ads.Tests/Specs/Story466_TheValidatorStillRefusesAStray555.cs instead.

namespace GenWave.Tts.Tests.Specs;

using System.Text.RegularExpressions;
using GenWave.Core.Domain;

public static class FeatureTheexamplephoneneverairs
{
    static readonly Regex ExamplePhonePattern = new(@"555-01\d{2}", RegexOptions.Compiled);

    static AdScriptWriteRequest Request(string sponsorName) =>
        new(sponsorName, null, null, 30, AudiencePosture.Everyone, 200, 0.4);

    public sealed class ScenarioThePromptForOneSponsor
    {
        // Given: AdScriptPromptBuilder for slug "acme", built twice
        readonly string firstExample;
        readonly string secondExample;

        public ScenarioThePromptForOneSponsor()
        {
            firstExample = ExamplePhonePattern.Match(AdScriptPromptBuilder.BuildSystemPrompt(Request("acme"))).Value;
            secondExample = ExamplePhonePattern.Match(AdScriptPromptBuilder.BuildSystemPrompt(Request("acme"))).Value;
        }

        /// <summary>AC1 — the same 555-01xx example both times</summary>
        [Fact]
        public void IsDeterministic() => Assert.Equal(("555-0115", "555-0115"), (firstExample, secondExample));
    }

    public sealed class ScenarioThePromptsForTwoSponsors
    {
        // Given: slugs "acme" and "zenith"
        readonly string acmeExample;
        readonly string zenithExample;

        public ScenarioThePromptsForTwoSponsors()
        {
            acmeExample = AdScriptPromptBuilder.ExamplePhone("acme");
            zenithExample = AdScriptPromptBuilder.ExamplePhone("zenith");
        }

        /// <summary>AC2 — different examples (pinned pair)</summary>
        [Fact]
        public void DiffersPerSponsor() => Assert.Equal(("555-0115", "555-0129"), (acmeExample, zenithExample));
    }
}
