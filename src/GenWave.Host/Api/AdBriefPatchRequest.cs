namespace GenWave.Host.Api;

/// <summary>
/// <c>PATCH /api/ad-briefs/{id}</c>'s request body (SPEC F162.1; gh-#704). Sparse, by the gh-#670 rule: an
/// absent or null field stays as it is; <see cref="Clear"/> is the only way to empty one. A body with no field
/// at all is a 400.
/// </summary>
/// <param name="Enabled">The brief's new enabled state. Any brief, pack or owner.</param>
/// <param name="Premise">A new premise. Owner briefs only; blank reads as unchanged.</param>
/// <param name="Tone">A new tone hint. Owner briefs only; blank reads as unchanged.</param>
/// <param name="Structure">A new structure hint. Owner briefs only; blank reads as unchanged.</param>
/// <param name="Clear">Wire names of fields to empty: <c>tone</c>, <c>structure</c> (<see cref="PatchClear"/>).</param>
public sealed record AdBriefPatchRequest(
    bool? Enabled = null,
    string? Premise = null,
    string? Tone = null,
    string? Structure = null,
    IReadOnlyList<string>? Clear = null);
