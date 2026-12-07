namespace GenWave.Core.TalkRules;

/// <summary>
/// The narrow read the snapshot writer uses to fill <see cref="TalkSnapshot.Openers"/> (F220.33). Pure input for the rules:
/// the judge never calls it, so a replay reproduces its verdicts.
/// </summary>
public interface IOpenerHistory
{
    /// <summary>
    /// Reads <paramref name="personaId"/>'s opener inputs as of <paramref name="now"/>. The usual openers come from the 7 days
    /// before the shift started, so a lock-in this shift cannot exempt itself. The shift start is the earliest line the DJ wrote
    /// under <paramref name="shiftKey"/> (the key carries no clock time), or <paramref name="now"/> when there is none yet. With
    /// no <paramref name="shiftKey"/>, the "shift" starts 60 minutes before <paramref name="now"/> and the recent openers are
    /// the DJ's lines from that hour. Null when the history could not be read.
    /// </summary>
    Task<TalkOpeners?> ReadAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct);
}
