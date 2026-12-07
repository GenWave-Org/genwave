using System.Globalization;
using System.Text;

namespace GenWave.Core.TalkRules;

/// <summary>The one definition of a line's opener (F220.31), shared by whatever reads openers and whatever judges them.</summary>
public static class TalkOpener
{
    /// <summary>
    /// The first two words of <paramref name="line"/>, lower case, punctuation stripped (letters and digits stay), joined by a
    /// space: "Oh, gang!" gives "oh gang". Null for a line of fewer than two words.
    /// </summary>
    public static string? Of(string line)
    {
        var words = new List<string>(2);
        foreach (var raw in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var word = Clean(raw);
            if (word.Length == 0)
            {
                continue;
            }

            words.Add(word);
            if (words.Count == 2)
            {
                return string.Join(' ', words);
            }
        }

        return null;
    }

    private static string Clean(string raw)
    {
        var builder = new StringBuilder(raw.Length);
        foreach (var c in raw.Where(char.IsLetterOrDigit))
        {
            builder.Append(char.ToLower(c, CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}
