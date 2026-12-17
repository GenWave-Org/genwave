using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>The overused words and phrases that ship with the station (F221.11), in one place.</summary>
public static class ShippedTalkWords
{
    public static TalkList<string> Entries { get; } = new(
    [
        "timeless", "legendary", "iconic", "embrace", "embracing", "unleash", "unleashed", "unforgettable",
        "captivating", "enchanting", "vibrant", "symphony", "tapestry", "bustling", "journey",
        "in for a treat", "get ready to", "get ready for",
    ]);
}
