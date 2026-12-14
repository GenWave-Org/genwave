namespace GenWave.Ads;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Tts;

/// <summary>
/// The one place that builds an <see cref="AdScriptWriter.WriteAsync"/> call's own
/// <see cref="AdScriptWriteRequest"/> (PLAN T441), so both <see cref="AdSpotWorker"/>'s tick loop and
/// <see cref="AdSpotJobService"/>'s own write job build it from the SAME sponsor
/// the SAME way — one adapter, not two copies drifting apart. Neither caller's own choice of premise/
/// tone/target length changes: each still hands in whatever it always did, this type just assembles
/// them.
/// </summary>
internal static class AdScriptRequests
{
    /// <summary>
    /// Builds the <see cref="AdScriptWriteRequest"/> a caller hands to
    /// <see cref="AdScriptWriter.WriteAsync"/>.
    /// </summary>
    /// <param name="sponsor">The sponsor the generated line is written for — every contact fact
    /// (<see cref="Sponsor.Tagline"/>/<see cref="Sponsor.About"/>/<see cref="Sponsor.Phone"/>/
    /// <see cref="Sponsor.Address"/>/<see cref="Sponsor.Website"/>) rides straight through, and
    /// <see cref="Sponsor.Tone"/> rides as <see cref="AdScriptWriteRequest.HouseTone"/> on every
    /// caller (the house-tone fallback a brief-less spot still gets).</param>
    /// <param name="premise">The writing hint — <c>AdBrief.Premise</c> for the stock worker, an owner
    /// spot's own <c>Brief</c> for a write job — or <see langword="null"/>.</param>
    /// <param name="tone">A per-call tone override — <c>AdBrief.Tone</c> for the stock worker, or
    /// <see langword="null"/> for a write job (a spot has no tone column of its own; the sponsor's own
    /// <see cref="Sponsor.Tone"/> already rides as <see cref="AdScriptWriteRequest.HouseTone"/>
    /// regardless of this parameter).</param>
    /// <param name="spotSeconds">The target air length the script is judged against.</param>
    public static AdScriptWriteRequest Build(
        Sponsor sponsor, string? premise, string? tone, int spotSeconds, AudiencePosture posture,
        int maxLineChars, double toleranceRatio, string? structure = null) =>
        new(
            sponsor.Name, premise, tone, spotSeconds, posture, maxLineChars, toleranceRatio,
            Tagline: sponsor.Tagline, About: sponsor.About, Phone: sponsor.Phone, Address: sponsor.Address,
            Website: sponsor.Website, HouseTone: sponsor.Tone, IsPackOwned: sponsor.PackSlug is not null,
            Structure: structure);

    /// <summary>
    /// The validator's own request for one write request — the single mapping the ad snapshot uses. The owner-sponsor
    /// skips (SPEC F172.5, PLAN T438 ruling): <see cref="AdScriptWriteRequest.IsPackOwned"/> answers "does the SPONSOR
    /// belong to a pack" — it reads sponsor.PackSlug, never brief.PackSlug.
    /// </summary>
    internal static AdScriptValidationRequest ValidationRequestFor(AdScriptWriteRequest request) => new(
        request.Posture, request.MaxLineChars, request.SpotSeconds, request.ToleranceRatio,
        SponsorName: request.SponsorName, SponsorPhone: request.Phone, IsPackOwned: request.IsPackOwned);
}
