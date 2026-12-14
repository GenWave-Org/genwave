// STORY-426 — Plain-sentence scripts are accepted (SPEC F174.6 · PLAN T444)

using GenWave.Ads.Tests.Fakes;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

namespace GenWave.Ads.Tests.Specs;

public static class FeaturePlainSentenceScriptsAreAccepted
{
    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    static readonly AdScriptValidationRequest DefaultRequest = new(
        Posture: AudiencePosture.Everyone, MaxLineChars: 200, SpotSeconds: 30, ToleranceRatio: 0.4);

    static AdScriptValidationResult Validate(string script, AdScriptValidationRequest? request = null) =>
        AdScriptValidator.Validate(script, request ?? DefaultRequest, new FakePatterDurationEstimator());

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioUntaggedLinesBecomeAnnouncer
    {
        [Fact]
        public void ThreeUntaggedLinesBecomeThreeAnnouncerLines()
        {
            var result = AdScriptParser.Parse(
                "Corner Coffee.\nOpen at six.\nWorth waking up for.", maxLineChars: 200);

            var accepted = Assert.IsType<AdScriptValidationResult.Accepted>(result);
            Assert.Equal(["ANNOUNCER", "ANNOUNCER", "ANNOUNCER"], accepted.Script.Lines.Select(line => line.Tag));
        }

        [Fact]
        public void TheTextsAndOrderArePreserved()
        {
            var result = AdScriptParser.Parse(
                "Corner Coffee.\nOpen at six.\nWorth waking up for.", maxLineChars: 200);

            var accepted = Assert.IsType<AdScriptValidationResult.Accepted>(result);
            Assert.Equal(
                ["Corner Coffee.", "Open at six.", "Worth waking up for."],
                accepted.Script.Lines.Select(line => line.Text));
        }

        [Fact]
        public void SingleUntaggedLineBecomesOneAnnouncerLine()
        {
            var result = AdScriptParser.Parse("Just one line.", maxLineChars: 200);

            var accepted = Assert.IsType<AdScriptValidationResult.Accepted>(result);
            var line = Assert.Single(accepted.Script.Lines);
            Assert.Equal("ANNOUNCER", line.Tag);
            Assert.Equal("Just one line.", line.Text);
        }

        [Fact]
        public void APlainSentenceWithAnInteriorColonStaysUntagged()
        {
            // PLAN T444 ruling: an untagged line is never split — "The deal" has a lowercase-led
            // colon prefix (untagged per IsTaggedLine), so the whole sentence becomes one ANNOUNCER
            // line's text, verbatim, not truncated at the interior colon.
            var result = AdScriptParser.Parse(
                "Corner Coffee opens at six.\nThe deal: two for one until nine.\nSee you there.",
                maxLineChars: 200);

            var accepted = Assert.IsType<AdScriptValidationResult.Accepted>(result);
            Assert.Equal(["ANNOUNCER", "ANNOUNCER", "ANNOUNCER"], accepted.Script.Lines.Select(line => line.Tag));
            Assert.Equal("The deal: two for one until nine.", accepted.Script.Lines[1].Text);
        }
    }

    // ---------------------------------------------------------------------
    // SAD PATH (segregated)
    // ---------------------------------------------------------------------

    public sealed class ScenarioRefusingMixedAndStillValidating
    {
        [Fact]
        public void MixedTaggedAndUntaggedRefusesWithFormat()
        {
            var result = AdScriptParser.Parse(
                "ANNOUNCER: Corner Coffee.\nOpen at six.\nWorth waking up for.", maxLineChars: 200);

            var refused = Assert.IsType<AdScriptValidationResult.Refused>(result);
            Assert.Equal(AdScriptRuleIds.Format, refused.Violation.RuleId);
            Assert.Equal("line 2 has no voice tag while others do", refused.Violation.Reason);
        }

        [Fact]
        public void AMixedScriptWhereTheUntaggedLineIsFirstNamesLineOne()
        {
            var result = AdScriptParser.Parse(
                "Open at six.\nANNOUNCER: Corner Coffee.", maxLineChars: 200);

            var refused = Assert.IsType<AdScriptValidationResult.Refused>(result);
            Assert.Equal(AdScriptRuleIds.Format, refused.Violation.RuleId);
            Assert.Equal("line 1 has no voice tag while others do", refused.Violation.Reason);
        }

        [Fact]
        public void ABlankInteriorLineDoesNotShiftTheNamedLineNumber()
        {
            // PLAN T444 ruling: blanks are dropped before the 1-based line count that names a
            // violation runs, so the blank line 2 in the raw script never makes "Open at six." read
            // as line 3.
            var result = AdScriptParser.Parse("ANNOUNCER: Corner Coffee.\n\nOpen at six.", maxLineChars: 200);

            var refused = Assert.IsType<AdScriptValidationResult.Refused>(result);
            Assert.Equal(AdScriptRuleIds.Format, refused.Violation.RuleId);
            Assert.Equal("line 2 has no voice tag while others do", refused.Violation.Reason);
        }

        [Fact]
        public void AnUntaggedLineOverTheBudgetStillRefusesOnTheBudget()
        {
            var overBudgetLine = new string('x', 201);

            var result = AdScriptParser.Parse(overBudgetLine, maxLineChars: 200);

            var refused = Assert.IsType<AdScriptValidationResult.Refused>(result);
            Assert.Equal(AdScriptRuleIds.Format, refused.Violation.RuleId);
            Assert.Contains("per-line budget", refused.Violation.Reason, StringComparison.Ordinal);
        }

        [Fact]
        public void APlainSentenceScriptWithANon555NumberRefusesOnThe555Rule()
        {
            // AdScriptRuleIds.PhoneShape is STORY-426's "the 555 rule" — the SAME shipped check
            // Story390 pinned, unchanged by the plain-sentence pre-pass (SPEC F160.3).
            var result = Validate("Corner Coffee.\nCall us at (406) 222-0100 today.");

            var refused = Assert.IsType<AdScriptValidationResult.Refused>(result);
            Assert.Equal(AdScriptRuleIds.PhoneShape, refused.Violation.RuleId);
        }
    }
}
