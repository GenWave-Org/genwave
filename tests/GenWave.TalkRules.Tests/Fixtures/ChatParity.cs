using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Tts;

namespace GenWave.TalkRules.Tests.Fixtures;

/// <summary>Runs one crosstalk reply through the rules on a snapshot the real source built.</summary>
internal static class ChatParity
{
    static readonly DateTimeOffset Now = TalkSnapshots.DjLine(string.Empty).LocalNow;
    static readonly string[] KeepTags = ["[laughs]"];

    /// <summary>Builds a reply from its HOST and NEIGHBOR lines, alternating from HOST.</summary>
    public static string Reply(params string[] lines) =>
        string.Join('\n', lines.Select((text, index) => $"{(index % 2 == 0 ? "HOST" : "NEIGHBOR")}: {text}"));

    /// <summary>Whether the rule flags each reply.</summary>
    public static List<bool> Verdicts(IJudgingTalkRule rule, IReadOnlyList<string> replies) =>
        [.. replies.Select(reply => rule.Judge(SnapshotOf(reply)) is not null)];

    /// <summary>Whether the rule flags each reply against its <paramref name="targetSeconds"/>.</summary>
    public static List<bool> LengthVerdicts(IJudgingTalkRule rule, IReadOnlyList<string> replies, int targetSeconds) =>
        [.. replies.Select(reply => rule.Judge(SnapshotOf(reply, targetSeconds)) is not null)];

    static TalkSnapshot SnapshotOf(string reply, int targetSeconds = 600)
    {
        // The parser's own line hygiene, so a rejected reply still gives the lines the writer would have held.
        var lines = reply.Split('\n').Select(line => line.Split(':', 2)).Select(parts => new CrosstalkAiredLine(
            parts[0] == "HOST" ? CrosstalkSpeaker.Host : CrosstalkSpeaker.Neighbor,
            LlmCopyWriter.ApplyCopyHygiene(parts[1], KeepTags),
            false));
        var card = new PersonaCard(PersonaCard.CurrentSchemaVersion, "Flip", "", "", [], new VoiceSpec("", "af_nova", 1.0, "en"), 0, [], []);
        var request = new CrosstalkExchangeRequest(card, card, "GenWave", null, null, Now);
        var input = new ChatSnapshotInput(request, 1, new CrosstalkAiredScript([.. lines]), "America/Edmonton", targetSeconds, 400, [], []);
        return new ChatSnapshotSource(new FixedAudiencePosture()).BuildAsync(input, CancellationToken.None)
            .AsTask().GetAwaiter().GetResult();
    }
}
