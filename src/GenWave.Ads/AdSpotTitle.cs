namespace GenWave.Ads;

/// <summary>
/// The one spelling of a spot's default title, <c>"&lt;sponsor name&gt; spot"</c> (SPEC F171.7): the
/// worker's generated spots and a <c>POST /api/ads</c> that carries no title both use it, so the
/// booth log and the admin UI cannot drift apart (gh-#719).
/// </summary>
public static class AdSpotTitle
{
    public static string For(string sponsorName) => $"{sponsorName} spot";
}
