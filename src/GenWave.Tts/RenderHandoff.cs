using GenWave.Core.Domain;
using GenWave.Core.TalkRules;

namespace GenWave.Tts;

/// <summary>
/// What a render hands out of the single-flight section (where it is planned) to the caller that records the line
/// (where it is settled). One per on-air render.
/// </summary>
sealed class RenderHandoff
{
    /// <summary>
    /// The accepted attempt (SPEC F220.13). The caller records the utterance (if there is one), then hands this back to the
    /// flow with the utterance id. Null when nothing was accepted (template or dropped).
    /// </summary>
    public DjLineAcceptedTalk? AcceptedTalk { get; set; }
}
