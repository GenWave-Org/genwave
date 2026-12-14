namespace GenWave.Ads.Tests.Fakes;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.TalkRules;
using GenWave.Tts;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Builds the ad flow the host runs: the real <see cref="AdRulesFlow"/> over the four real ad rules, with a check log that keeps nothing.</summary>
public static class RealAdRulesFlow
{
    public static IAdRulesFlow Build(IPatterDurationEstimator? estimator = null, IStationEventSink? events = null) =>
        new AdRulesFlow(
            new AdSnapshotSource(estimator ?? new FakePatterDurationEstimator()),
            new TalkRuleBook(
                [new FitsTimeRule(), new OtherBrandsRule(), new PhoneNumberRule(), new CleanLanguageRule()],
                new InMemoryTalkRuleSwitches(), NullLogger<TalkRuleBook>.Instance),
            new DiscardingTalkCheckLog(), events ?? new RecordingStationEventSink(),
            new FakeStationIdentityProvider(new StationIdentity("station-1", "Test Station", "station_voice")),
            new FixedStationClock(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero)),
            NullLogger<AdRulesFlow>.Instance);
}
