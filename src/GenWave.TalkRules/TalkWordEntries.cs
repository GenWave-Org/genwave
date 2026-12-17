using GenWave.Core;

namespace GenWave.TalkRules;

/// <summary>How an entry on the overused-words list is written down (F221.15). Shared so the list and the usage count tidy alike.</summary>
internal static class TalkWordEntries
{
    /// <summary>The most characters an entry may have once tidied.</summary>
    public const int MaxCharacters = 60;

    /// <summary>The most characters of raw text read before it is tidied, so a huge text is never tokenised.</summary>
    public const int MaxRawCharacters = 200;

    /// <summary>Why an entry is refused for its length.</summary>
    public static readonly string TooLongReason = $"Keep it to {MaxCharacters} characters or fewer.";

    /// <summary>True when the raw text is too long to tidy: such text is refused without tidying.</summary>
    public static bool TooLongToTidy(string text) => text.Length > MaxRawCharacters;

    /// <summary>The words of the text, lower-case, joined by single spaces: nothing but letters, digits and spaces is left.</summary>
    public static string Tidy(string text) => string.Join(' ', WordTokens.Of(text));
}
