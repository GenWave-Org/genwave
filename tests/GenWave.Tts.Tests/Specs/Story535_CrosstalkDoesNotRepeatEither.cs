// STORY-535 — Crosstalk does not repeat either (gh-#293 gh-#920 · SPEC F218.14 · PLAN T694)
//
// Entry point: CrosstalkScriptWriter.WriteExchangeAsync, with a scripted LLM, a recording utterance
// store seeded per persona, the real RepetitionCheck and a recording event sink.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.Events;
using GenWave.Memory;
using GenWave.Tts.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

public static class FeatureCrosstalkDoesNotRepeatEither
{
    const long HostId = 7;
    const long NeighborId = 8;
    const long ShowId = 3;

    const string HostOne = "HOST: Welcome back everybody, the lights are low and the records are warm.";
    const string NeighborOne = "NEIGHBOR: Always a pleasure to sit beside you on a night like this.";
    const string HostTwo = "HOST: Let me tell you about the odd little shop around the corner.";
    const string NeighborTwo = "NEIGHBOR: Funny, I walked past that very place on my way in.";

    /// <summary>Said by the host's own history, near-verbatim in <see cref="HostTwo"/>.</summary>
    const string HostHistory = "Now let me tell you about the odd little shop around the corner today.";
    /// <summary>Said by the neighbour's own history, copied by the host in the crossed exchange.</summary>
    const string NeighborHistory = "Sometimes the quiet hours on this station feel like a secret handshake.";

    const string FreshHostTwo = "HOST: Here is something nobody asked for, a long story about socks.";

    static string Script(params string[] lines) => string.Join('\n', lines);

    static string TextOf(string taggedLine) => taggedLine[(taggedLine.IndexOf(':') + 1)..].Trim();

    sealed record Run(
        CrosstalkWriteResult Result, List<string> UserPrompts, RecordingUtteranceStore Store,
        RecordingStationEventSink Events, LlmCallRing Ring)
    {
        public IReadOnlyList<CrosstalkAiredLine> Lines => (Result as CrosstalkWriteResult.Accepted)?.Script.Lines ?? [];

        public IEnumerable<string> TextsOf(CrosstalkSpeaker speaker) =>
            Lines.Where(l => l.Speaker == speaker).Select(l => l.Text);
    }

    static UtteranceEntry Seed(long id, long personaId, string text) =>
        new(id, personaId, null, UtteranceKind.Patter, "LeadIn",
            ShiftKey.Unscheduled(personaId, new DateOnly(2026, 11, 9)), text, false, DateTimeOffset.UnixEpoch, null);

    static PersonaCard CardNamed(string name) =>
        new(PersonaCard.CurrentSchemaVersion, name, "", "Soul line.", [],
            new VoiceSpec("kokoro", "af_heart", 1.0, "en"), 0.0, [], []);

    /// <param name="histories">Seeded into the store as given; each persona only ever reads its own.</param>
    static Run Write(
        string[] replies, IReadOnlyList<UtteranceEntry> histories, bool withIds = true, bool withMemory = true)
    {
        var prompts = new List<string>();
        var store = new RecordingUtteranceStore();
        store.Seeded.AddRange(histories);
        var events = new RecordingStationEventSink();
        var ring = new LlmCallRing(new TestOptionsMonitor<LlmOptions>(new LlmOptions()));
        var writer = new CrosstalkScriptWriter(
            QuirkSpecHarness.ScriptedHttp(prompts, replies),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions { Endpoint = "http://fake-llm.local", Model = "m", TimeoutSeconds = 5, MaxCopyChars = 450 }),
            new TestOptionsMonitor<CrosstalkOptions>(new CrosstalkOptions()),
            new LlmCallRecorder(ring, new LlmCallCauseCounters(TimeProvider.System)),
            new FakeDegradationModeReader(),
            NullLogger<CrosstalkScriptWriter>.Instance,
            TimeProvider.System, QuirkSpecHarness.ChatFlow(events),
            utteranceStore: withMemory ? store : null);

        var request = new CrosstalkExchangeRequest(
            CardNamed("Nova"), CardNamed("Rex"), "GenWave", ShowName: "Night Shift", Daypart: null,
            StationLocalNow: new DateTimeOffset(2026, 11, 9, 22, 0, 0, TimeSpan.Zero),
            HostPersonaId: withIds ? HostId : null, NeighborPersonaId: withIds ? NeighborId : null,
            ShowId: withIds ? ShowId : null);
        var result = writer.WriteExchangeAsync(request, CancellationToken.None).GetAwaiter().GetResult();
        return new Run(result, prompts, store, events, ring);
    }

    static readonly UtteranceEntry[] OwnHistories =
    [
        Seed(1, HostId, HostHistory),
        Seed(2, NeighborId, NeighborHistory),
    ];

    static readonly string FourLines = Script(HostOne, NeighborOne, HostTwo, NeighborTwo);

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    // AC1 — each speaker, their own history
    public sealed class ScenarioEachSpeakerTheirOwnHistory
    {
        // Given personas A and B with their own utterances, each said by the OTHER speaker's line now
        // When  an exchange is written

        // A's line copies B's history and B's line copies A's history: checked against the wrong
        // speaker's history they WOULD hit; checked against their own they do not.
        static readonly string Crossed = Script(
            HostOne,
            "NEIGHBOR: Now let me tell you about the odd little shop around the corner today.",
            "HOST: Sometimes the quiet hours on this station feel like a secret handshake, friends.",
            NeighborTwo);

        readonly Run run = Write([Crossed], OwnHistories);

        [Fact]
        public void ASLinesAreCheckedOnlyAgainstASHistoryAndBSAgainstBS() =>
            Assert.Equal(
                (1, 4, 0),
                (run.UserPrompts.Count, run.Lines.Count, run.Events.Events.OfType<RepeatCaught>().Count()));
    }

    // AC2 — each line is on the record
    public sealed class ScenarioEachLineIsOnTheRecord
    {
        // Given an accepted exchange of four lines
        // When  it is stored

        readonly Run run = Write([FourLines], []);

        [Fact]
        public void FourUtteranceRowsExistKindCrosstalkSegmentKindCrosstalkLineTwoPerPersona() =>
            Assert.Equal(
                [(HostId, UtteranceKind.Crosstalk, "CrosstalkLine"), (HostId, UtteranceKind.Crosstalk, "CrosstalkLine"),
                 (NeighborId, UtteranceKind.Crosstalk, "CrosstalkLine"), (NeighborId, UtteranceKind.Crosstalk, "CrosstalkLine")],
                run.Store.Recorded.Select(u => (u.PersonaId, u.Kind, u.SegmentKind)).OrderBy(t => t.PersonaId));

        [Fact]
        public void TheRowsCarryTheRawLineTextsInOrder() =>
            Assert.Equal(
                [TextOf(HostOne), TextOf(NeighborOne), TextOf(HostTwo), TextOf(NeighborTwo)],
                run.Store.Recorded.Select(u => u.Text));

        [Fact]
        public void TheRowsAreNotFallbacksAndCarryTheShow() =>
            Assert.Equal(
                Enumerable.Repeat((false, (long?)ShowId), 4),
                run.Store.Recorded.Select(u => (u.Fallback, u.ShowId)));
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    // Back-compat — without persona ids the writer is exactly what it was
    public sealed class ScenarioWithoutPersonaIdsNothingIsCheckedOrStored
    {
        // Given a request that carries no persona ids and a reply that repeats a seeded history
        // When  an exchange is written

        readonly Run run = Write([FourLines], OwnHistories, withIds: false);

        [Fact]
        public void TheWriterMakesOneCallAndStoresNothing() =>
            Assert.Equal((1, 4, 0), (run.UserPrompts.Count, run.Lines.Count, run.Store.Recorded.Count));
    }

    public sealed class ScenarioWithoutTheMemoryServicesNothingIsCheckedOrStored
    {
        // Given a writer built without a check or a store
        // When  an exchange is written

        readonly Run run = Write([FourLines], OwnHistories, withMemory: false);

        [Fact]
        public void TheWriterMakesOneCallAndStoresNothing() =>
            Assert.Equal((1, 4, 0), (run.UserPrompts.Count, run.Lines.Count, run.Store.Recorded.Count));
    }
}
