using GenWave.Core.Domain;

namespace GenWave.Host.Api;

/// <summary>
/// Import-boundary check for <see cref="PersonaCard.Color"/> (gh-#261). An imported card is never rewritten, so
/// only a malformed token is refused; a well-formed token this station does not know (a newer palette) is kept
/// verbatim and renders the default.
/// </summary>
internal static class PersonaCardColorValidator
{
    /// <summary>The problem with <paramref name="card"/>'s colour, or <see langword="null"/> when it is absent or well formed.</summary>
    internal static string? FirstProblem(PersonaCard card) =>
        card.Color is null || DjColors.IsWellFormed(card.Color)
            ? null
            : "color must be a lowercase token such as \"teal\" (letters, digits and hyphens, up to 24 characters).";
}
