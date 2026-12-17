using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>Who spoke a line, for rules that judge each speaker on their own.</summary>
internal static class TalkLineSpeaker
{
    /// <summary>A DJ line has one speaker. A chat line maps its role label to a side's persona; a side with no persona id has no speaker.</summary>
    public static TalkSpeaker? Of(TalkSnapshot talk, TalkLine line)
    {
        if (talk.Kind == TalkKinds.DjLine)
            return talk.Speakers.FirstOrDefault();

        var personaId = line.Speaker switch
        {
            "HOST" => talk.Chat?.HostPersonaId,
            "NEIGHBOR" => talk.Chat?.NeighborPersonaId,
            _ => null,
        };
        return talk.Speakers.FirstOrDefault(speaker => speaker.PersonaId == personaId);
    }
}
