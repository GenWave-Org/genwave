using System.Globalization;
using GenWave.Core.Abstractions;
using GenWave.Core.TalkRules;
using GenWave.Tts;

namespace GenWave.TalkRules;

/// <summary>
/// Says their own name sometimes. Shaping only: one roll per break, made here (<see cref="ISelfNameRoll"/>: <see cref="Random.Shared"/> at
/// <see cref="LlmPromptBuilder.SelfNameMentionProbability"/>, as <c>LlmCopyWriter</c> rolls today). On a hit, a DJ with a persona section is asked
/// to work their on-air name in: the note is <see cref="LlmPromptBuilder.BuildSelfNameMentionLine"/>, the line the persona section carries too.
/// The persona gate is <see cref="LlmPromptBuilder.HasPersonaSection(GenWave.Core.Domain.Persona?, GenWave.Core.Domain.PersonaCard?, GenWave.Core.Domain.QuirkSelection?)"/>
/// on the persona and card alone (the quirk pick is <c>catchphrase-limits</c>'s). The speaker and the sign-in gap are checked first, then the roll is taken for every DJ break with one;
/// a break where the DJ's next sign-in is not yet due (<see cref="SignInSpacing.IsDue"/>, F222.4) is skipped before the roll; a switched-off rule never reaches it. It marks nothing and keeps no state. A fault in a store is not swallowed here: the rule book reports it as "Could not shape" (F220.9).
/// </summary>
public sealed class SelfNameRule(ISelfNameRoll roll, IPersonaStore personas, IPersonaCardByIdSource cards) : IShapingTalkRule
{
    public string Id => "self-name";

    public TalkKinds CanCover => TalkKinds.DjLine;

    public TalkKinds OnByDefault => TalkKinds.DjLine;

    public TalkRuleDescription Describe() => new(
        "Says their own name sometimes",
        $"On about {Percent(LlmPromptBuilder.SelfNameMentionProbability)} of breaks, asks the DJ to work their own on-air name in once, where it lands naturally, but only when the DJ has not said their name or their usual opening words in the last 5 to 10 of their lines. A DJ with no personality text of their own is never asked.",
        "Real radio DJs now and then say who they are, and a name said every break would turn into a tic.",
        "The roll lands, and the lead-in is asked to say \"you're with Flip\".");

    /// <summary>"15%" whatever the machine's culture (gh-#1050): the admin page shows this text.</summary>
    static string Percent(double share) => (share * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    public async ValueTask<RuleShaping?> ShapeAsync(TalkSnapshot before, CancellationToken ct)
    {
        // F222.4: the name only rolls when a sign-in is due, so this never fights sign-in-spacing's "leave your name out".
        if (before.Speakers.FirstOrDefault() is not { } speaker || !SignInSpacing.IsDue(before) || !roll.Rolls())
            return null;

        var persona = await personas.GetByIdAsync(speaker.PersonaId, ct);
        var card = await cards.GetCardAsync(speaker.PersonaId, ct);
        if (!LlmPromptBuilder.HasPersonaSection(persona, card) || LlmPromptBuilder.ResolveName(persona, card) is not { } name)
            return null;

        return new RuleShaping(LlmPromptBuilder.BuildSelfNameMentionLine(name), null);
    }
}
