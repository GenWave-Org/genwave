using GenWave.Core.Domain;
using GenWave.Core.TalkRules;

namespace GenWave.Tts;

/// <summary>
/// What an on-air render hands across the single-flight section: the caller's step that records an accepted line (run
/// INSIDE the gate, so the next queued render's recent-openers read sees the row), and what the render hands back (the
/// accepted attempt and the recorded copy). One per on-air render.
/// </summary>
sealed class RenderHandoff
{
    /// <summary>
    /// The accepted attempt (SPEC F220.13). Handed back to the flow with the utterance id once the caller has it. Null when
    /// nothing was accepted (template or dropped).
    /// </summary>
    public DjLineAcceptedTalk? AcceptedTalk { get; set; }

    /// <summary>
    /// The caller's step that stores an accepted line (its cleaned text in, the stamped copy out). Run inside the single-flight
    /// gate, right after acceptance, on the caller's token (not the render's timeout): a slow database insert holds the gate, so
    /// queued renders and previews wait (previews may get busy). Null for renders that record no utterance (announcements).
    /// </summary>
    public Func<string, CancellationToken, Task<SegmentCopy>>? RecordAccepted { get; set; }

    /// <summary>The copy <see cref="RecordAccepted"/> returned. Null when it did not run (nothing accepted, or no recorder).</summary>
    public SegmentCopy? Recorded { get; set; }
}
