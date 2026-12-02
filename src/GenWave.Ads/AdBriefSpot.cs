using GenWave.Core.Domain;

namespace GenWave.Ads;

/// <summary>
/// What a spot written from a brief looks like before its script lands — shared by
/// <see cref="AdSpotWorker"/>'s refill pass and the Briefs tab's "Write a spot" button (gh-#690).
/// </summary>
public static class AdBriefSpot
{
    /// <summary>The length of every spot written from a brief.</summary>
    public const int SpotSeconds = 30;

    /// <summary>The brief text a spot keeps: premise, with tone in brackets when both are set.</summary>
    public static string? Summary(AdBrief brief) => (brief.Premise, brief.Tone) switch
    {
        (null, null) => null,
        ({ } premise, null) => premise,
        (null, { } tone) => tone,
        ({ } premise, { } tone) => $"{premise} ({tone})",
    };

    /// <summary>A pack brief's spot is <see cref="AdSource.Pack"/>; every other is <see cref="AdSource.Llm"/> (SPEC F159.1).</summary>
    public static AdSource SourceFor(AdBrief brief) => brief.PackSlug is not null ? AdSource.Pack : AdSource.Llm;

    /// <summary>
    /// An empty draft for <paramref name="brief"/>, ready for a write job to fill in its script. The write job reads only
    /// the spot's own brief text, so the brief's structure is folded into it too — the model still sees it, and the owner
    /// can read and edit it on the draft.
    /// </summary>
    public static NewAdSpot EmptyDraft(AdBrief brief, string sponsorName) =>
        new(brief.SponsorId, AdSpotTitle.For(sponsorName), DraftText(brief), Script: null, SourceFor(brief), brief.PackSlug,
            SpotSeconds, VoicePlan: null, BedMediaId: null, AdState.Draft, FailReason: null);

    /// <summary><see cref="Summary"/>, plus "Structure: …" when the brief has one.</summary>
    public static string? DraftText(AdBrief brief) => (Summary(brief), brief.Structure) switch
    {
        (var summary, null) => summary,
        (null, { } structure) => $"Structure: {structure}",
        ({ } summary, { } structure) => $"{summary}. Structure: {structure}",
    };
}
