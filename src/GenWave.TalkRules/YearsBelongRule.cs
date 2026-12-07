using System.Globalization;
using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>
/// Years that belong (F220.32, gh-#1028). Judging only: flags a year in a DJ line that is not the track's catalog year or the crossing track's
/// (give or take one), the current local year, or a year already in the track's or crossing track's title or album, the offered facts or the
/// owner's message. A decade is not a year. A break whose track has no catalog year is not judged. The catalog year is often a reissue year,
/// so a correct original year can be flagged; that cost is accepted.
/// </summary>
public sealed class YearsBelongRule : IJudgingTalkRule
{
    public string Id => "years-belong";

    public TalkKinds CanCover => TalkKinds.DjLine;

    public TalkKinds OnByDefault => TalkKinds.DjLine;

    public TalkRuleDescription Describe() => new(
        "Years that belong",
        "Flags a year in the line that is not the track's year in the catalog (give or take one), the crossing track's year, this year, or a year already in a title, an album, an offered fact or the owner's message. Years can be spoken or in digits. A decade like the seventies is not a year, and a track with no year in the catalog is not checked.",
        "A made-up year tells listeners something untrue about the song.",
        "The catalog says 1994, and the line says the track came out in nineteen seventy-two.");

    public RuleFlag? Judge(TalkSnapshot after)
    {
        if (after.Track is not { Year: { } catalogYear } track)
            return null;

        var allowed = AllowedYears(after, track);
        var wrong = YearReader.Read(RuleText.Of(after)).Where(year => !allowed.Contains(year)).Distinct().ToList();
        if (wrong.Count == 0)
            return null;

        var said = string.Join(" and ", wrong.Select(Digits));
        return new RuleFlag(
            "The line names a year that does not belong to the track.",
            $"Say {Digits(catalogYear)} instead of {said}, or leave the year out.",
            string.Join(", ", wrong.Select(Digits)));
    }

    private static HashSet<int> AllowedYears(TalkSnapshot snapshot, TalkTrack track)
    {
        var allowed = new HashSet<int> { snapshot.LocalNow.Year };
        var tracks = track.Crossing is { } crossing ? new[] { track, crossing } : [track];
        foreach (var each in tracks)
        {
            if (each.Year is { } year)
                allowed.UnionWith([year - 1, year, year + 1]);
            allowed.UnionWith(YearReader.Read(each.Title));
            allowed.UnionWith(YearReader.Read(each.Album));
        }

        foreach (var fact in snapshot.Facts ?? TalkList<string>.Empty)
            allowed.UnionWith(YearReader.Read(fact));
        allowed.UnionWith(YearReader.Read(snapshot.OwnerMessageCore));
        return allowed;
    }

    private static string Digits(int year) => year.ToString(CultureInfo.InvariantCulture);
}
