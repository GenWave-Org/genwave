namespace GenWave.Memory;

/// <summary>
/// Words that never make a repeat on their own (SPEC F218.11). Stop words match exactly; a non-stop name word also
/// matches with a trailing "s" or "ed" ("Duran's", "remastered"). No stemming beyond that.
/// Track facts are the title, artist and album words (and their forms) plus year facts; persona and station words
/// are plain exclusions. A year fact is a year digit token, or a year number word next to another word or digit of the SAME
/// year ("nineteen fifty nine"); a lone number word ("this one is for you") is ordinary text. Each year is its own set, so words
/// of two years never pair across them ("seventy" of 1978 and "two" of 2002 are not "seventy two").
/// </summary>
sealed class ExcludedWords(
    IReadOnlySet<string> stop,
    IReadOnlySet<string> otherNames,
    IReadOnlySet<string> trackNames,
    IReadOnlyList<IReadOnlySet<string>> years)
{
    /// <summary>Per token of the candidate: is it a year fact (digits alone, number words only beside another token of the same year).</summary>
    public bool[] YearFacts(string[] tokens)
    {
        var facts = new bool[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            foreach (var year in years)
            {
                if (!year.Contains(tokens[i]))
                    continue;
                facts[i] = IsDigits(tokens[i]) ||
                    (i > 0 && year.Contains(tokens[i - 1])) ||
                    (i + 1 < tokens.Length && year.Contains(tokens[i + 1]));
                if (facts[i])
                    break;
            }
        }
        return facts;
    }

    /// <summary>True if the token is not a year fact, stop word, or name word or form.</summary>
    public bool IsFresh(string token, bool isYearFact) =>
        !isYearFact && !stop.Contains(token) && !IsName(otherNames, token) && !IsName(trackNames, token);

    /// <summary>True if the token is a year fact or a title, artist or album word (or a form of one).</summary>
    public bool IsTrackFact(string token, bool isYearFact) =>
        isYearFact || IsName(trackNames, token);

    static bool IsDigits(string token) => token.All(char.IsAsciiDigit);

    static bool IsName(IReadOnlySet<string> names, string token) =>
        names.Contains(token) || IsNameForm(names, token);

    static bool IsNameForm(IReadOnlySet<string> names, string token) =>
        (token.EndsWith('s') && names.Contains(token[..^1])) ||
        (token.EndsWith("ed", StringComparison.Ordinal) && names.Contains(token[..^2]));
}
