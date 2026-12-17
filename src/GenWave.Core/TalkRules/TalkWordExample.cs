namespace GenWave.Core.TalkRules;

/// <summary>One aired line that held an entry: the line, sound tags stripped, and who said it.</summary>
public sealed record TalkWordExample(string Said, string Speaker);
