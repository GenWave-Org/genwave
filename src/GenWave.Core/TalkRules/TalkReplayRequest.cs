namespace GenWave.Core.TalkRules;

/// <summary>What to replay: the kinds and the window start.</summary>
public sealed record TalkReplayRequest(TalkKinds Kinds, DateTimeOffset Since);
