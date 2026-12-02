namespace GenWave.Host.Api;

/// <summary>
/// <c>PUT /api/ad-briefs/{id}</c>'s request body (gh-#704) — a full replace of an owner brief's three
/// writing hints, not a sparse edit: a blank or <see langword="null"/> field is stored empty. The sponsor
/// is fixed once a brief exists; a different sponsor is a new brief.
/// </summary>
public sealed record AdBriefUpdateRequest(string? Premise, string? Tone, string? Structure);
