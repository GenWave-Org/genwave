using System.Globalization;
using System.Text.RegularExpressions;

namespace GenWave.TalkRules;

/// <summary>
/// Reads the years 1900-2099 out of spoken text, in digits ("1972") or words ("nineteen seventy-two", "nineteen oh five",
/// "nineteen hundred", "two thousand and ten", "twenty twenty-six"). A decade ("1970s", "the seventies", "nineteen seventies")
/// is not a year, and digits inside a longer number are not read. Pure.
/// </summary>
internal static partial class YearReader
{
    private const int FirstYear = 1900;
    private const int LastYear = 2099;

    private static readonly string[] Units = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];
    private static readonly string[] Teens = ["ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    // A four-digit 19xx/20xx that is not part of a longer number or a price, and not a decade ("1970s", "1970's", "1970’s").
    [GeneratedRegex(@"(?<![\d,.$])(?:19|20)\d{2}(?![\d]|,\d|\.\d|['’]?s\b)", RegexOptions.CultureInvariant)]
    private static partial Regex DigitYear();

    // Word and optional trailing 's, split so the possessive is decided once, in Tokenize.
    [GeneratedRegex(@"(?<word>[a-z]+)(?<possessive>['’]s\b)?", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    public static IReadOnlyList<int> Read(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];

        var years = new List<int>();
        foreach (Match match in DigitYear().Matches(text))
            years.Add(int.Parse(match.Value, CultureInfo.InvariantCulture));

        var tokens = Tokenize(text.ToLowerInvariant());
        for (var i = 0; i < tokens.Length; i++)
        {
            // A phrase yields no year when any of its tokens, or the token right after it, is a decade; never a shorter year.
            if (SpelledYearAt(tokens, i) is { } phrase && !TouchesDecade(tokens, i, phrase.Last) && phrase.Year is >= FirstYear and <= LastYear)
                years.Add(phrase.Year);
        }
        return years;
    }

    private static bool TouchesDecade(YearToken[] tokens, int first, int last)
    {
        for (var index = first; index <= last; index++)
        {
            if (tokens[index].Decade)
                return true;
        }
        return last + 1 < tokens.Length && tokens[last + 1].Decade;
    }

    private static YearToken[] Tokenize(string text) =>
        [.. Word().Matches(text).Select(match => ToToken(match.Groups["word"].Value, match.Groups["possessive"].Success))];

    // One decade rule: a tens or teen word ("twenty".."ninety", "ten".."nineteen") with a plural or possessive ending
    // ("seventies", "twenties", "tens", "teens", "seventys", "seventy's") is a decade, however it is said ("twenty tens").
    // A unit with 's ("two's") is just the unit. "two thousand and ten's" yields no year: erring to no flag is the safe direction.
    private static YearToken ToToken(string word, bool possessive)
    {
        var (stem, plural) = StripPlural(word);
        return IsTensOrTeen(stem) && (plural || possessive) ? new YearToken(stem, true) : new YearToken(word, false);
    }

    private static (string Stem, bool Plural) StripPlural(string word) => word switch
    {
        _ when word.EndsWith("ies", StringComparison.Ordinal) => (word[..^3] + "y", true),
        _ when word.EndsWith('s') => (word[..^1], true),
        _ => (word, false),
    };

    private static bool IsTensOrTeen(string stem) =>
        stem == "teen" || Array.IndexOf(Tens, stem) >= 2 || Array.IndexOf(Teens, stem) >= 0;

    // Year and the index of the last token the phrase used.
    private static (int Year, int Last)? SpelledYearAt(YearToken[] tokens, int i) => tokens[i].Word switch
    {
        "nineteen" => NineteenHundreds(tokens, i + 1),
        "twenty" => TwentyHundreds(tokens, i + 1),
        "two" when At(tokens, i + 1) == "thousand" => TwoThousands(tokens, i + 1),
        _ => null,
    };

    // "nineteen" + hundred | oh/zero five | seventy-two | seventy | eleven.
    private static (int Year, int Last)? NineteenHundreds(YearToken[] tokens, int next) => At(tokens, next) switch
    {
        "hundred" => HundredAndRemainder(tokens, next + 1) is { } rest ? (1900 + rest.Year, rest.Last) : (1900, next),
        "oh" or "zero" => UnitAt(tokens, next + 1) is { } unit and > 0 ? (1900 + unit, next + 1) : null,
        not null => TwoDigit(tokens, next) is { } rest ? (1900 + rest.Year, rest.Last) : null,
        null => null,
    };

    // "nineteen hundred and five": the remainder after "and", 1..99.
    private static (int Year, int Last)? HundredAndRemainder(YearToken[] tokens, int index)
    {
        if (At(tokens, index) != "and")
            return null;
        return UnitAt(tokens, index + 1) is { } unit and > 0 ? (unit, index + 1) : TwoDigit(tokens, index + 1);
    }

    // "twenty" + twenty..ninety [unit] | oh five | ten..nineteen: "twenty twenty-six", "twenty ten", "twenty oh five".
    private static (int Year, int Last)? TwentyHundreds(YearToken[] tokens, int next) => At(tokens, next) switch
    {
        "oh" or "zero" => UnitAt(tokens, next + 1) is { } unit and > 0 ? (2000 + unit, next + 1) : null,
        not null => TwoDigit(tokens, next) is { } rest ? (2000 + rest.Year, rest.Last) : null,
        null => null,
    };

    // "two thousand" [and] one..nine | ten..nineteen | twenty..ninety [unit]. A bare "two thousand" is no year (usually a count),
    // and "two thousand five hundred" is a count too.
    private static (int Year, int Last)? TwoThousands(YearToken[] tokens, int thousand)
    {
        var next = thousand + 1;
        if (At(tokens, next) == "and")
            next++;

        (int Year, int Last)? spelled = UnitAt(tokens, next) is { } unit and > 0 ? (unit, next) : TwoDigit(tokens, next);
        if (spelled is not { } rest)
            return null;
        return At(tokens, rest.Last + 1) == "hundred" ? null : (2000 + rest.Year, rest.Last);
    }

    // A tens word with an optional unit ("seventy two") or a teen ("eleven"). Decade words are tokenized as tens, flagged Decade.
    private static (int Year, int Last)? TwoDigit(YearToken[] tokens, int index)
    {
        if (At(tokens, index) is not { } word)
            return null;
        var teen = Array.IndexOf(Teens, word);
        if (teen >= 0)
            return (10 + teen, index);

        var tens = Array.IndexOf(Tens, word);
        if (tens < 2)
            return null;
        return UnitAt(tokens, index + 1) is { } unit ? (tens * 10 + unit, index + 1) : (tens * 10, index);
    }

    private static int? UnitAt(YearToken[] tokens, int index) =>
        At(tokens, index) is { } word && Array.IndexOf(Units, word) is > 0 and var unit ? unit : null;

    private static string? At(YearToken[] tokens, int index) => index < tokens.Length ? tokens[index].Word : null;
}
