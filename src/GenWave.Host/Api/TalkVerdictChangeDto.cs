namespace GenWave.Host.Api;

public sealed record TalkVerdictChangeDto(long CheckId, string RuleId, TalkRuleFlagDto? Stored, TalkRuleFlagDto? Replayed);
