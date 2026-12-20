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
    /// The prompt a DJ line airs with: the rules' <paramref name="shaping"/> over the break's own inputs. Everything the shaped form
    /// ignores (self-name roll, quirk pick, recent lines, taste notes) is left out here, because the rules carry it.
    /// </summary>
    public static BreakPrompt ComposeAired(
        SegmentRequest request, Persona? persona, PersonaCard? card, int maxCopyChars, DateTimeOffset stationLocalNow,
        TalkShaping shaping, AiredBreakExtras? extras = null) =>
        Compose(new BreakPromptInputs(
            request, persona, card, MentionOwnName: false, Quirks: null, RecentLines: [], maxCopyChars, stationLocalNow,
            PreviouslyVoicedTasteNotes: [])
        {
            SoundTags = extras?.SoundTags,
            AnnouncementMessage = extras?.AnnouncementMessage,
            PatterFact = extras?.PatterFact,
            OriginalYear = extras?.OriginalYear,
            Shaping = shaping,
        });

    public static BreakPrompt Compose(BreakPromptInputs inputs)
    {
        var shaped = inputs.Shaping is not null;
        var personaSection = shaped
            ? LlmPromptBuilder.BuildShapedPersonaSection(inputs.Persona, inputs.Card)
            : LlmPromptBuilder.BuildPersonaSection(
                inputs.Persona, inputs.Card, inputs.MentionOwnName, inputs.Quirks, inputs.RecentLines, inputs.Taglines,
                inputs.Memory);
        var system = LlmPromptBuilder.BuildSystemPrompt(
            personaSection,
            inputs.MaxCopyChars,
            shaped ? null : inputs.StationLocalNow, // the clock guard line rides under "For this break" in rules form
            inputs.SoundTags,
            inputs.Shaping?.ForThisBreak(),
            shaped ? LlmPromptBuilder.HasPersonaSection(inputs.Persona, inputs.Card) : null);

        var clockLine = LlmPromptBuilder.BuildStationClockLine(inputs.StationLocalNow);
        var user = inputs.AnnouncementMessage is { } message
            ? LlmPromptBuilder.BuildAnnouncementUserContent(inputs.Request, clockLine, message)
            : LlmPromptBuilder.BuildUserContent(
                inputs.Request, clockLine, shaped ? [] : inputs.PreviouslyVoicedTasteNotes, inputs.PatterFact,
                shaped ? null : inputs.ShowFlavor, shaped ? null : inputs.Callback, inputs.OriginalYear);

        return new BreakPrompt(system, user);
    }
}
