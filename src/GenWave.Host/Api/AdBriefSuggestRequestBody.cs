namespace GenWave.Host.Api;

/// <summary>The <c>POST /api/ad-briefs/suggest</c> body (gh-#691): which sponsor to suggest a brief for.</summary>
public sealed record AdBriefSuggestRequestBody(long? SponsorId);
