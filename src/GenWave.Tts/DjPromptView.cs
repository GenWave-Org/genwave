using GenWave.Core.Domain;

namespace GenWave.Tts;

/// <summary>
/// gh-#273: the admin's read-only window on a DJ's system prompt. The prompt builder stays internal; this is the one public read.
/// </summary>
public static class DjPromptView
{
    /// <summary>The system prompt every break of this DJ shares; per-break lines are left out.</summary>
    public static string StandingSystemPrompt(Persona? persona, PersonaCard? card, int maxCopyChars, SoundTagOffer? soundTags) =>
        LlmPromptBuilder.BuildStandingSystemPrompt(persona, card, maxCopyChars, soundTags);
}
