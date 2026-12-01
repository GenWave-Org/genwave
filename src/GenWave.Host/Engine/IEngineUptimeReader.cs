namespace GenWave.Host.Engine;

/// <summary>
/// How long the engine itself has been running (gh-#540), read from Liquidsoap's own
/// <c>uptime</c> command — separate from the app's start time, so a gap between the two shows.
/// </summary>
public interface IEngineUptimeReader
{
    /// <summary>The engine's uptime; null when the engine can't be reached or its reply doesn't parse.
    /// Never throws for an engine fault — an About page must still render with the engine down.</summary>
    Task<TimeSpan?> ReadAsync(CancellationToken ct);
}
