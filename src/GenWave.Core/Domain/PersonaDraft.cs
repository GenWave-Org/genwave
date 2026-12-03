namespace GenWave.Core.Domain;

/// <summary>
/// Caller-supplied fields for creating or updating a <see cref="Persona"/> (SPEC F35.1, STORY-118).
/// Groups the writable fields into one parameter so
/// <see cref="Abstractions.IPersonaStore.CreateAsync"/>/<see cref="Abstractions.IPersonaStore.UpdateAsync"/>
/// stay within the house's ≤3-parameter guidance. <paramref name="Voice"/> of <c>""</c> means
/// "use the station default" — see <see cref="Persona.Voice"/>.
/// </summary>
/// <param name="Soul">
/// Optional direct edit of the persona card's <see cref="PersonaCard.Soul"/> (gh-#256): a
/// catalog-hired persona's narrative lives in the card (with its <c>Style:</c> line embedded), not
/// in the legacy <paramref name="Backstory"/>/<paramref name="Style"/> columns — the editor submits
/// the soul text verbatim for those personas. <see langword="null"/> (or blank) means "not editing
/// the soul": the store falls back to the legacy rebuild-from-backstory/style behavior, preserving
/// an existing non-empty soul when that rebuild would be empty.
/// </param>
/// <param name="Voices">
/// Optional per-engine voices, <c>{engine: voiceId}</c> (SPEC F219.10). <see langword="null"/> means "not editing
/// the map": the card's map is left exactly as it was. When given, <see cref="PersonaVoiceLockstep"/> folds it
/// into the card in lockstep with <paramref name="Voice"/>.
/// </param>
/// <param name="Color">
/// Optional palette token for the card's <see cref="PersonaCard.Color"/> (gh-#261). <see langword="null"/> means
/// "not editing the colour" unless <paramref name="ClearColor"/> is set, which empties it (the house
/// <c>clear</c> rule, gh-#670).
/// </param>
public sealed record PersonaDraft(
    string Name, string Backstory, string Style, string Voice, string? Soul = null,
    IReadOnlyDictionary<string, string>? Voices = null, string? Color = null, bool ClearColor = false);
