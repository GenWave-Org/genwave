namespace GenWave.Core.Domain;

/// <summary>
/// The nullable ad-spot columns a sparse edit may explicitly clear (gh-#670, gh-#725). A sparse
/// <see cref="AdSpotEdit"/> reads <see langword="null"/> as "leave unchanged"; a flag here is the only way
/// to set one of these columns back to empty. Title, sponsor and length are required columns and are never
/// clearable.
/// </summary>
[Flags]
public enum AdSpotClears
{
    None = 0,
    Brief = 1,
    Script = 2,
    VoicePlan = 4,
    BedMediaId = 8,
}
