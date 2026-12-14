using System.Text.Json;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.Tts;

namespace GenWave.TalkRules.Tests.Fixtures;

/// <summary>
/// Runs catchphrase fixtures through the rule on a snapshot
/// the real source built from a real quirk selection and tagline ledger result for the same card and rows.
/// </summary>
internal static class CatchphraseParity
{
    const long HostId = RepeatParity.HostId;
    const string PersonaName = "Flip";

    static readonly DateTimeOffset Now = TalkSnapshots.DjLine(string.Empty).LocalNow;
    static readonly TaglineLedger Ledger = new();

    /// <summary>The phrases the rule names for each case ("" when it names none).</summary>
    public static List<string> Verdicts(IJudgingTalkRule rule, IReadOnlyList<CatchphraseParityCase> cases) =>
        [.. cases.Select(c => rule.Judge(Snapshot(c))?.Evidence ?? string.Empty)];

    public static TalkSnapshot Snapshot(CatchphraseParityCase c, bool preview = false, bool withMemo = true)
    {
        var card = CardOf(c);
        var rows = RepeatParity.Rows(HostId, c.Recent);
        var selection = SelectionOf(c);
        var input = new DjLineSnapshotInput(
            Request(), 1, c.Copy, HostId, PersonaName, card, null, null, "America/Edmonton",
            [.. rows.Take(10)], rows, [], preview);
        var snapshot = new DjLineSnapshotSource(new FixedAudiencePosture(), Ledger).BuildAsync(input, CancellationToken.None)
            .AsTask().GetAwaiter().GetResult();
        return withMemo ? snapshot with { Memos = snapshot.Memos.With(CatchphraseLimitsMemo.RuleId, MemoOf(card, rows, selection)) } : snapshot;
    }

    /// <summary>The memo the rule's shaper writes for this card, rows and selection.</summary>
    static JsonElement MemoOf(PersonaCard card, IReadOnlyList<UtteranceEntry> rows, QuirkSelection selection)
    {
        var taglines = Ledger.Evaluate(card, rows.Take(10).ToList(), LlmCopyWriter.CappedNotSelectedRules(card, selection), Now);
        return JsonSerializer.SerializeToElement(
            CatchphraseLimitsMemo.Of(LegacyCatchphraseResult.From(card, selection, taglines)), TalkSnapshotJson.Options);
    }

    static QuirkSelection SelectionOf(CatchphraseParityCase c) =>
        c.CappedQuirk is { } quirk && c.CappedQuirkOffered ? new QuirkSelection([quirk], [quirk]) : QuirkSelection.None;

    static SegmentRequest Request() => new(SegmentKind.LeadIn, "af_heart", "GenWave", null, Now, "test-station");

    static PersonaCard CardOf(CatchphraseParityCase c) =>
        new(PersonaCard.CurrentSchemaVersion, PersonaName, c.Tagline, "", c.CappedQuirk is { } quirk ? [quirk] : [], new VoiceSpec("", "af_nova", 1.0, "en"), 0, [], [])
        {
            QuirkRules = c.CappedQuirk is { } capped ? [new QuirkRule(capped, MaxPerShift: 1)] : null,
        };
}
