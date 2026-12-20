namespace GenWave.PatterBench;

using GenWave.TalkRules;
using GenWave.Tts;

/// <summary>The self-name rule's roll at the on-air odds, drawn from the run's seeded random so the same run builds the same prompts.</summary>
internal sealed class BenchSelfNameRoll(Random random) : ISelfNameRoll
{
    public bool Rolls() => random.NextDouble() < LlmPromptBuilder.SelfNameMentionProbability;
}
