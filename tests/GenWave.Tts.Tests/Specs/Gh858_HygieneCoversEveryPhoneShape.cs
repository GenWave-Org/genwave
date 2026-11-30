// gh-#858 — the validator's phone shape (GenWave.Core.PhoneShape) and ad phone hygiene (AdScriptWriter) spell the shape twice.
// One shared shape list runs through both: whatever the validator would call a phone, hygiene has already rewritten or dropped.
// Bare 7+ digit runs are the one exception by design: hygiene leaves them, the validator refuses them.

using GenWave.Core;

namespace GenWave.Tts.Tests.Specs;

public static class FeatureHygieneCoversEveryPhoneShape
{
    /// <summary>Every phone shape <see cref="PhoneShape"/> documents, across each separator it accepts.</summary>
    public static TheoryData<string> Shapes() =>
    [
        "555-0142", "555.0142", "555 0142", "555\t0142",
        "800-555-0199", "800.555.0199", "800 555 0199", "800\t555\t0199",
        "800, 555, 0199", "800,555,0199", "800-555, 0199",
        "(800) 555-0199", "(800)555-0199", "(800) 555 0199", "(800)\t555-0199",
        "(555) 0142", "(555)0142", "(555)-0142", "(555)\t0142",
    ];

    public sealed class ScenarioNoPhoneOnFile
    {
        [Theory]
        [MemberData(nameof(Shapes), MemberType = typeof(FeatureHygieneCoversEveryPhoneShape))]
        public void TheValidatorFindsNoPhoneAfterHygiene(string shape)
        {
            Assert.Matches(PhoneShape.Regex, shape);
            Assert.DoesNotMatch(PhoneShape.Regex, AdScriptWriter.ApplyPhoneHygiene($"ANNOUNCER: Pie all night. Call {shape} today.", sponsorPhone: null));
        }
    }

    public sealed class ScenarioTheSponsorHasAPhone
    {
        const string SponsorPhone = "812-555-0199";

        [Theory]
        [MemberData(nameof(Shapes), MemberType = typeof(FeatureHygieneCoversEveryPhoneShape))]
        public void OnlyTheSponsorsNumberIsLeft(string shape)
        {
            var cleaned = AdScriptWriter.ApplyPhoneHygiene($"ANNOUNCER: Call {shape} today.", SponsorPhone);
            Assert.Equal([SponsorPhone], PhoneShape.Regex.Matches(cleaned).Select(match => match.Value));
        }
    }

    public sealed class ScenarioABareDigitRun
    {
        [Fact]
        public void HygieneLeavesItForTheValidatorToRefuse()
        {
            var cleaned = AdScriptWriter.ApplyPhoneHygiene("ANNOUNCER: Call 5550142 today.", sponsorPhone: null);
            Assert.Equal("ANNOUNCER: Call 5550142 today.", cleaned);
            Assert.Matches(PhoneShape.Regex, cleaned);
        }
    }
}
