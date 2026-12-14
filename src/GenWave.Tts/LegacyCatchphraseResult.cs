using GenWave.Core.Domain;

namespace GenWave.Tts;

/// <summary>
/// What the <see cref="Core.Abstractions.IQuirkSelector"/> and <see cref="Core.Abstractions.ITaglineLedger"/>
/// decided for one break; <see cref="CatchphraseLimitsMemo.Of"/> turns it into the memo the catchphrase rule judges.
/// </summary>
/// <param name="Quirks">What the selector handed the writer.</param>
/// <param name="Allowed">Tagline spans the ledger lets be said now.</param>
/// <param name="Unavailable">Tagline spans over quota, cooling down, or spent.</param>
/// <param name="Spent">The capped rules the selector did not hand this break, the ones saying one is a flag.</param>
public sealed record LegacyCatchphraseResult(
    QuirkSelection Quirks,
    IReadOnlyList<string> Allowed,
    IReadOnlyList<string> Unavailable,
    IReadOnlyList<string> Spent)
{
    /// <summary>
    /// Builds it from the break's selection and tagline statuses, splitting the taglines and finding the spent rules.
    /// </summary>
    public static LegacyCatchphraseResult From(PersonaCard? card, QuirkSelection quirks, IReadOnlyList<TaglineStatus> taglines) =>
        new(
            quirks,
            taglines.Where(t => t.Available).Select(t => t.Span).ToList(),
            taglines.Where(t => !t.Available).Select(t => t.Span).ToList(),
            LlmCopyWriter.CappedNotSelectedRules(card, quirks));
}
