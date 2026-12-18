namespace GenWave.Core.TalkRules;

/// <summary>
/// When a DJ may next sign in (F222). A sign-in is a line that holds the DJ's whole name or starts with one of their usual openers.
/// After one, the next is due on the g-th line after it, g from <see cref="MinGap"/> to <see cref="MaxGap"/>, picked from that line by a fixed hash so
/// it is unpredictable on air but the same on every read, restart and replay. The one definition the sign-in rule and the self-name rule share. Pure.
/// </summary>
public static class SignInSpacing
{
    /// <summary>The rule's id.</summary>
    public const string RuleId = "sign-in-spacing";

    /// <summary>The shortest gap: a sign-in, four lines without, then the fifth may sign in.</summary>
    public const int MinGap = 5;

    /// <summary>The longest gap.</summary>
    public const int MaxGap = 10;

    /// <summary>
    /// True when <paramref name="text"/> holds <paramref name="speakerName"/> as a whole word sequence, or its opener (<see cref="TalkOpener.Of"/>) is one of
    /// <paramref name="usualOpeners"/>. The station's name alone is not a sign-in; a blank name never matches.
    /// </summary>
    public static bool IsSignIn(string text, string speakerName, IReadOnlyCollection<string> usualOpeners) =>
        WordTokens.ContainsPhrase(text, speakerName)
        || (TalkOpener.Of(text) is { } opener && usualOpeners.Contains(opener, StringComparer.Ordinal));

    /// <summary>
    /// The gap after the sign-in <paramref name="personaId"/> wrote at <paramref name="writtenAt"/>, <see cref="MinGap"/> to <see cref="MaxGap"/> inclusive.
    /// A fixed arithmetic mix (splitmix64), never <c>HashCode</c> or <c>string.GetHashCode</c>, which differ per process.
    /// </summary>
    public static int GapAfter(long personaId, DateTimeOffset writtenAt)
    {
        unchecked
        {
            var mixed = Mix((ulong)personaId + 0x9E3779B97F4A7C15UL);
            mixed = Mix(mixed ^ (ulong)writtenAt.UtcTicks);
            return MinGap + (int)(mixed % (ulong)(MaxGap - MinGap + 1));
        }
    }

    /// <summary>
    /// The first speaker's usual openers from <see cref="TalkSnapshot.Openers"/>; none when it is null or <see cref="TalkOpeners.TooFewLines"/>, so the name alone counts.
    /// The one place both <see cref="IsDue"/> and the rule's note and ask read them.
    /// </summary>
    public static IReadOnlyList<string> UsualOpeners(TalkSnapshot snapshot) =>
        snapshot.Openers is { TooFewLines: false } openers ? [.. openers.Usual] : [];

    /// <summary>
    /// True when the first speaker of <paramref name="snapshot"/> may sign in on the line being written: they have no sign-in in the rows we hold, or the
    /// newest one is far enough back. A talk with no speaker is due (nothing to space). Usual openers come from <see cref="UsualOpeners"/>.
    /// </summary>
    /// <remarks>Relies on <see cref="TalkSnapshot.RecentLines"/> being newest first (see <see cref="TalkRecentLine"/>): the first sign-in found is the newest, and it alone decides.</remarks>
    public static bool IsDue(TalkSnapshot snapshot)
    {
        if (snapshot.Speakers.FirstOrDefault() is not { } speaker)
            return true;

        var usual = UsualOpeners(snapshot);
        var rows = snapshot.RecentLines.Where(row => row.PersonaId == speaker.PersonaId).ToList(); // newest first
        for (var newer = 0; newer < rows.Count; newer++)
        {
            if (IsSignIn(rows[newer].Text, speaker.Name, usual))
                return newer + 1 >= GapAfter(speaker.PersonaId, rows[newer].WrittenAt);
        }

        return true;
    }

    private static ulong Mix(ulong value)
    {
        unchecked
        {
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            return value ^ (value >> 31);
        }
    }
}
