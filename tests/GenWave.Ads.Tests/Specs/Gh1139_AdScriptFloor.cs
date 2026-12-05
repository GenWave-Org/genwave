// gh-#1139 — a spot's script can be far shorter than its length (a 30 s spot aired 5 s).
// Dean's ruling 2026-12-05: under half the spot length, a generated draft is refused (so the writer re-asks);
// an owner's script still saves and carries a warning instead.

using GenWave.Ads.Tests.Fakes;
using GenWave.Core.Domain;

namespace GenWave.Ads.Tests.Specs;

public static class FeatureAdScriptFloor
{
    static readonly AdScriptValidationRequest ThirtySeconds = new(
        Posture: AudiencePosture.Everyone, MaxLineChars: 200, SpotSeconds: 30, ToleranceRatio: 0.4);

    // The script that aired 5 s for a 30 s spot (spot 23): 64 spoken characters, about 4.3 s at 15 a second.
    const string OneSentence = "ANNOUNCER: Wire Diner is open late. Come in from the cold and stay a while.";

    // 240 characters: 16 s, just over the 15 s floor.
    static readonly string JustEnough = "ANNOUNCER: " + new string('a', 120) + "\nANNOUNCER: " + new string('b', 120);

    static readonly FakePatterDurationEstimator Estimator = new();

    public sealed class ScenarioAGeneratedDraftUnderHalfIsRefused
    {
        [Fact]
        public void ItIsRefusedAsTooShort()
        {
            var refused = Assert.IsType<AdScriptValidationResult.Refused>(
                AdScriptValidator.ValidateGenerated(OneSentence, ThirtySeconds, Estimator));
            Assert.Equal(AdScriptRuleIds.TooShort, refused.Violation.RuleId);
        }

        [Fact]
        public void TheReasonNamesTheFloor() =>
            Assert.Contains(
                "at least 15.0s",
                Assert.IsType<AdScriptValidationResult.Refused>(
                    AdScriptValidator.ValidateGenerated(OneSentence, ThirtySeconds, Estimator)).Violation.Reason,
                StringComparison.Ordinal);

        [Fact]
        public void ADraftOverHalfIsAccepted() =>
            Assert.IsType<AdScriptValidationResult.Accepted>(AdScriptValidator.ValidateGenerated(JustEnough, ThirtySeconds, Estimator));

        [Fact]
        public void AnotherRefusalStillWinsFirst() =>
            Assert.Equal(
                AdScriptRuleIds.AudiencePosture,
                Assert.IsType<AdScriptValidationResult.Refused>(
                    AdScriptValidator.ValidateGenerated("ANNOUNCER: This deal is shit hot.", ThirtySeconds, Estimator)).Violation.RuleId);
    }

    public sealed class ScenarioAnOwnersShortScriptStillSaves
    {
        [Fact]
        public void TheOwnerCheckAcceptsIt() =>
            Assert.IsType<AdScriptValidationResult.Accepted>(AdScriptValidator.Validate(OneSentence, ThirtySeconds, Estimator));

        [Fact]
        public void ItCarriesAShortfall()
        {
            var shortfall = AdScriptValidator.ShortfallOf(OneSentence, 30, Estimator);

            Assert.NotNull(shortfall);
            Assert.Equal(4.3, shortfall.ReadSeconds, 1);
            Assert.Equal(15.0, shortfall.MinimumSeconds);
        }

        [Fact]
        public void ALongEnoughScriptHasNone() => Assert.Null(AdScriptValidator.ShortfallOf(JustEnough, 30, Estimator));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void AnEmptyScriptHasNone(string? script) =>
            Assert.Null(AdScriptValidator.ShortfallOf(script, 30, Estimator));
    }
}
