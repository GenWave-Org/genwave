using GenWave.Core;

namespace GenWave.TalkRules;

/// <summary>How an entry on the overused-words list is written down (F221.15). Shared so the list and the usage count tidy alike.</summary>
internal static class TalkWordEntries
{
    /// <summary>The words of the text, lower-case, joined by single spaces: nothing but letters, digits and spaces is left.</summary>
    public static string Tidy(string text) => string.Join(' ', WordTokens.Of(text));
}
