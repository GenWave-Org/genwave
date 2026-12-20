namespace GenWave.Tts;

/// <summary>The optional inputs of an aired break prompt; each is null when the break has none (gh-#1169).</summary>
/// <param name="SoundTags">The sound-tag offer the break's voice engine takes.</param>
/// <param name="AnnouncementMessage">The owner's message core, when the line is an announcement.</param>
/// <param name="PatterFact">The context fact the break may weave in.</param>
/// <param name="OriginalYear">The current track's original release year.</param>
internal sealed record AiredBreakExtras(
    SoundTagOffer? SoundTags = null, string? AnnouncementMessage = null, string? PatterFact = null, int? OriginalYear = null);
