namespace GenWave.Tts;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// The one owner of <see cref="TtsSegmentSource"/>'s cache key (gh-#819): both render arms hash here, over the same
/// <see cref="Hash"/> plumbing (pipe-joined terms → UTF-8 → SHA-256 → upper hex). The key names the clip file on the
/// TTS cache volume, which outlives every redeploy and is never swept for evergreen clips — so any change to a term,
/// its order or its formatting re-renders the station's whole cache. <c>Gh819_RenderKeyPinned</c> pins both formulas.
///
/// <para>
/// <b>Disjoint key spaces.</b> The ambient formula and the snapshot formula never produce the same digest for the
/// same <c>(text, voice, stationId)</c> (see <c>SpeakerSnapshotFingerprint</c>), so the first snapshot-driven render of
/// an evergreen <c>StationId</c>/<c>LeadIn</c>/<c>BackAnnounce</c> clip re-synthesizes even when the ambient arm already
/// cached that text, and leaves the ambient file orphaned. An accepted one-time cost, not a bug.
/// </para>
/// </summary>
static class TtsRenderKey
{
    /// <summary>
    /// The snapshot arm (SPEC F189.3, STORY-456, PLAN T526): text, voice, engine, stationId, then the snapshot's own
    /// content hash — which already folds every ambient term (station + card corrections/pronunciations, the merge
    /// policy version, pace) at resolve time, so re-hashing them here would be redundant, not more correct.
    /// <paramref name="engine"/> is the stable engine name that will render (SPEC F219.21): another engine is a new key.
    /// </summary>
    public static string ComputeSnapshotHash(
        string text, string voice, string engine, string stationId, string speakerContentHash) =>
        Hash(text, voice, engine, stationId, speakerContentHash);

    /// <summary>
    /// The ambient arm (no planned speaker). Every term below is there so the very next render re-keys — and so
    /// re-synthesizes — when anything that changes the spoken audio changes:
    /// <list type="bullet">
    /// <item>The station and active-card correction fingerprints (SPEC F68.5, F71.7) and the station and card
    /// pronunciation fingerprints: a settings save, a card edit or a persona switch re-keys. They are deterministic
    /// content fingerprints, never a process-local version counter — a counter resets to 0 on restart and would collide
    /// with pre-redeploy files, resurrecting stale pronunciation on an evergreen clip forever. The old file is simply
    /// orphaned. The key can lag a real card edit by the persona caches' own staleness bound; a station with no
    /// persona folds to a stable "no card rules" sentinel.</item>
    /// <item><paramref name="mergePolicyVersion"/>: the algorithm that resolves a station/card overlap changed, with
    /// neither rule set moving.</item>
    /// <item><paramref name="pace"/> (SPEC F98.2, PLAN T140): the actual value, invariant culture (a comma-decimal host
    /// locale must never split the key). Pace is invisible in the text, so without it an edited rate would keep serving
    /// the old clip.</item>
    /// </list>
    /// </summary>
    public static string ComputeAmbientHash(
        string text, string voice, string engine, string stationId, string correctionsContentHash, string personaCorrectionsContentHash,
        string pronunciationsContentHash, string personaPronunciationsContentHash, string mergePolicyVersion, double pace) =>
        Hash(
            text, voice, engine, stationId, correctionsContentHash, personaCorrectionsContentHash,
            pronunciationsContentHash, personaPronunciationsContentHash, mergePolicyVersion,
            pace.ToString("0.####", CultureInfo.InvariantCulture));

    static string Hash(params string[] terms) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", terms))));
}
