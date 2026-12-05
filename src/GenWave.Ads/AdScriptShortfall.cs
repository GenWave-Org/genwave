namespace GenWave.Ads;

/// <summary>
/// gh-#1139: a script that reads for less than half its spot's length — <see cref="ReadSeconds"/> is the estimate
/// (<see cref="AdScriptValidator"/>'s own house rate), <see cref="MinimumSeconds"/> the least it should read for.
/// </summary>
public sealed record AdScriptShortfall(double ReadSeconds, double MinimumSeconds);
