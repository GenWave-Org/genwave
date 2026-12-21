using GenWave.Core.Domain;
using GenWave.Core.TalkRules;

namespace GenWave.Tts;

/// <summary>
/// The one place a break's system and user prompts are composed from <see cref="LlmPromptBuilder"/>
/// (SPEC F218.27). <see cref="LlmCopyWriter"/> and tools/PatterBench both compose the prompt that airs through
/// <see cref="ComposeAired"/>, with the rules' shaping, so the two cannot drift (gh-#1169).
/// </summary>
internal static class BreakPromptComposer
{
    /// <summary>
    /// The prompt a DJ line airs with: the rules' <paramref name="shaping"/> over the break's own inputs. The rules carry the
    /// self-name roll, quirk pick, recent lines, taste notes, show flavour, callback ask and the clock guard line, so none
    /// of them is an input here.
    /// </summary>
    public static BreakPrompt ComposeAired(
        SegmentRequest request, Persona? persona, PersonaCard? card, int maxCopyChars, DateTimeOffset stationLocalNow,
        TalkShaping shaping, AiredBreakExtras? extras = null)
    {
        var system = LlmPromptBuilder.BuildSystemPrompt(
            LlmPromptBuilder.BuildShapedPersonaSection(persona, card),
            maxCopyChars,
            extras?.SoundTags,
            shaping.ForThisBreak(),
            LlmPromptBuilder.HasPersonaSection(persona, card));

        var clockLine = LlmPromptBuilder.BuildStationClockLine(stationLocalNow);
        var user = extras?.AnnouncementMessage is { } message
            ? LlmPromptBuilder.BuildAnnouncementUserContent(request, clockLine, message)
            : LlmPromptBuilder.BuildUserContent(
                request, clockLine, extras?.PatterFact, extras?.OriginalYear);

        return new BreakPrompt(system, user);
    }
}
