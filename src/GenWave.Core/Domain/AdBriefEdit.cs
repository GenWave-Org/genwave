namespace GenWave.Core.Domain;

/// <summary>
/// A sparse edit of an owner ad brief (gh-#704, following the gh-#670 rule). <see langword="null"/> leaves a
/// field unchanged; <see cref="Clears"/> is the only way to empty tone or structure. The premise is required
/// and can only be replaced, never cleared.
/// </summary>
public sealed record AdBriefEdit(string? Premise, string? Tone, string? Structure, AdBriefClears Clears);

/// <summary>The optional ad-brief fields a sparse edit may explicitly clear (gh-#704, gh-#670).</summary>
[Flags]
public enum AdBriefClears
{
    None = 0,
    Tone = 1,
    Structure = 2,
}
