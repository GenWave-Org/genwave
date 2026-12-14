namespace GenWave.Ads.Tests.Fakes;

using GenWave.Core.Abstractions;
using GenWave.Core.TalkRules;

/// <summary>An <see cref="ITalkCheckLog"/> that takes every record and keeps none.</summary>
public sealed class DiscardingTalkCheckLog : ITalkCheckLog
{
    public bool TryRecord(TalkCheckRecord record) => true;
}
