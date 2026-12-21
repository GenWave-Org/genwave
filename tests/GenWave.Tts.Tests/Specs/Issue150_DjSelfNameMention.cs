// gh-#150 — personas: DJs should occasionally mention their own name.
//
// BDD specification — xUnit. Real radio DJs occasionally say their own name on air. On a
// SelfNameMentionProbability fraction of persona-voiced breaks, the persona section carries one
// extra instruction line asking the DJ to work their own name in naturally. The roll itself is
// taken by the self-name rule (TalkRules Story570_ClockNameTasteFlavourShapers), which offers the
// line under "For this break"; the persona section itself carries no name line. These specs pin the
// line's text (BuildSelfNameMentionLine, which the rule calls) and that the persona section stays clean.

using GenWave.Core.Domain;

namespace GenWave.Tts.Tests.Specs;

public static class FeatureDjSelfNameMention
{
    static Persona BuildPersona() => new(1, "DJ Nova", "", "", "", DateTime.UtcNow, DateTime.UtcNow);

    static PersonaCard BuildCard(string soul = "A washed-up 90s radio jock chasing one more big break.") =>
        new(
            SchemaVersion: 1,
            Name: "DJ Nova",
            Tagline: "",
            Soul: soul,
            Quirks: [],
            Voice: new VoiceSpec(Engine: "", VoiceId: "", Pace: 1.0, Language: "en"),
            EnergyDisposition: 0,
            Lore: [],
            Corrections: []);

    public static class ScenarioTheNameLine
    {
        [Fact]
        public static void The_line_asks_the_dj_to_work_their_own_name_in()
        {
            var line = LlmPromptBuilder.BuildSelfNameMentionLine("DJ Nova");

            Assert.Contains("Name note: your on-air name is DJ Nova", line);
            Assert.Contains("work your own name", line);
        }
    }

    public static class ScenarioThePersonaSectionCarriesNoNameLine
    {
        [Fact]
        public static void The_section_carries_no_name_line()
        {
            var section = LlmPromptBuilder.BuildPersonaSection(BuildPersona(), BuildCard());

            Assert.NotNull(section);
            Assert.DoesNotContain("Name note:", section);
        }
    }

    public static class ScenarioNoPersonaNeverHasASection
    {
        [Fact]
        public static void No_persona_yields_no_section()
        {
            Assert.Null(LlmPromptBuilder.BuildPersonaSection(persona: null, card: null));
        }

        [Fact]
        public static void A_persona_with_nothing_to_show_stays_neutral()
        {
            // The "neutral otherwise" half of F35.2: a named persona whose soul and quirks are both empty
            // falls back to the neutral scaffold.
            Assert.Null(LlmPromptBuilder.BuildPersonaSection(BuildPersona(), BuildCard(soul: "")));
        }
    }
}
