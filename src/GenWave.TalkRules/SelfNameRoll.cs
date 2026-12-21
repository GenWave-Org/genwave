using GenWave.Tts;

namespace GenWave.TalkRules;

/// <summary>
/// Today's roll: <see cref="Random.Shared"/> against <see cref="LlmPromptBuilder.SelfNameMentionProbability"/>, the source and the odds
/// the name line has always used.
/// </summary>
public sealed class SelfNameRoll : ISelfNameRoll
{
    public bool Rolls() => Random.Shared.NextDouble() < LlmPromptBuilder.SelfNameMentionProbability;
}
