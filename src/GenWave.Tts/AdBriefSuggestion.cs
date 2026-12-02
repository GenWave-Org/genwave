namespace GenWave.Tts;

/// <summary>What <see cref="AdBriefSuggester"/> needs about the sponsor (gh-#691). <paramref name="UsedPremises"/> are the
/// sponsor's existing briefs, so the suggestion picks a different angle.</summary>
public sealed record AdBriefSuggestRequest(
    string SponsorName,
    string? About,
    string? Tagline,
    string? HouseTone,
    IReadOnlyList<string> UsedPremises);

/// <summary>The outcome of one <see cref="AdBriefSuggester.SuggestAsync"/> call (gh-#691).</summary>
public abstract record AdBriefSuggestResult
{
    AdBriefSuggestResult() { }

    /// <summary>A premise and (when the model gave one) a tone, ready to fill the add form. Never saved here.</summary>
    public sealed record Suggested(string Premise, string? Tone) : AdBriefSuggestResult;

    /// <summary>No suggestion. <paramref name="NoModel"/> is true when the station has no language model set up.</summary>
    public sealed record Failed(string Reason, bool NoModel) : AdBriefSuggestResult;
}
