namespace GenWave.Core.Abstractions;

/// <summary>
/// gh-#982 — how many stock lines aired because a DJ line repeated and the re-ask repeated too
/// (SPEC F218.12). Display only: repeats never count toward Soft mode.
/// </summary>
public interface IRepeatStockLineReader
{
    /// <summary>The count since <paramref name="since"/>; null when the station database can't be read.</summary>
    Task<int?> CountSinceAsync(DateTimeOffset since, CancellationToken ct);
}
