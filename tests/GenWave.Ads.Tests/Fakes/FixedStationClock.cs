namespace GenWave.Ads.Tests.Fakes;

using GenWave.Core.Abstractions;

/// <summary>An <see cref="IStationClockProvider"/> pinned to one instant, in UTC.</summary>
public sealed class FixedStationClock(DateTimeOffset localNow) : IStationClockProvider
{
    public DateTimeOffset LocalNow => localNow;

    public TimeZoneInfo Zone => TimeZoneInfo.Utc;
}
