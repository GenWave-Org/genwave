namespace GenWave.Core.Domain;

/// <summary>Ad spots per working state (gh-#695); retired spots are left out.</summary>
public sealed record AdSpotStateCounts(int Draft, int Approved, int Rendering, int Ready, int Failed);
