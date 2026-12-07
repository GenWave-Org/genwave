namespace GenWave.Core.TalkRules;

/// <summary>
/// The narrow reads the snapshot writer uses to fill <see cref="TalkSnapshot.Openers"/> (F220.33). Pure input for the rules:
/// the judge never calls it, so a replay reproduces its verdicts. Split in two because the halves change at different rates:
/// the usual openers are fixed for a shift (the writer caches them), the recent ones move with every line.
/// </summary>
public interface IOpenerHistory
{
    /// <summary>
    /// Reads <paramref name="personaId"/>'s usual openers from the 7 days before the shift started, so a lock-in this shift
    /// cannot exempt itself. The shift start is the earliest line the DJ wrote under <paramref name="shiftKey"/> (the key
    /// carries no clock time), or <paramref name="now"/> when there is none yet. With no <paramref name="shiftKey"/>, the
    /// "shift" starts 60 minutes before <paramref name="now"/>. Null when the history could not be read.
    /// </summary>
    Task<UsualOpeners?> ReadUsualAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct);

    /// <summary>
    /// Reads the openers of <paramref name="personaId"/>'s last 4 accepted lines under <paramref name="shiftKey"/> (the last
    /// 60 minutes before <paramref name="now"/> when there is no shift), newest first. Null when the history could not be read.
    /// </summary>
    Task<TalkList<string>?> ReadRecentAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct);
}
