namespace GenWave.Core.TalkRules;

/// <summary>What a replay found: per-rule counts and the changed verdicts (F220.26).</summary>
public sealed record TalkReplayReport(TalkList<TalkRuleReplayCount> Counts, TalkList<TalkVerdictChange> Changes);
