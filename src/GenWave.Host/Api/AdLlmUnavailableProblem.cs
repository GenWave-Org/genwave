using Microsoft.AspNetCore.Mvc;

namespace GenWave.Host.Api;

/// <summary>
/// The 503 both "write" entry points (<c>POST /api/ad-briefs/{id}/write-spot</c> and
/// <c>POST /api/ads/{id}/write</c>) answer while the station's language model is unreachable
/// (<c>DegradationMode.Hard</c>, gh-#1199). One shape, one wording, so the admin UI branches on a single
/// <see cref="Type"/> and the two controllers never drift apart.
/// </summary>
public static class AdLlmUnavailableProblem
{
    public const string Type = "ad_llm_unavailable";

    public static ProblemDetails Create() => new()
    {
        Status = StatusCodes.Status503ServiceUnavailable,
        Title  = "Service unavailable.",
        Type   = Type,
        Detail = "The station can't use its language model right now, so no draft was made. Check the LLM tile on the dashboard, then try again.",
    };
}
