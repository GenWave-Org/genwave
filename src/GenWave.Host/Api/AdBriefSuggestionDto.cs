namespace GenWave.Host.Api;

/// <summary>A suggested brief (gh-#691). Fills the add form; nothing is saved until the owner adds it.</summary>
public sealed record AdBriefSuggestionDto(string Premise, string? Tone);
