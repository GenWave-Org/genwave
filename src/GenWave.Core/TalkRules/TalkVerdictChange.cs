namespace GenWave.Core.TalkRules;

/// <summary>A stored verdict that today's rules no longer match.</summary>
public sealed record TalkVerdictChange(long CheckId, string RuleId, RuleFlag? Stored, RuleFlag? Replayed);
