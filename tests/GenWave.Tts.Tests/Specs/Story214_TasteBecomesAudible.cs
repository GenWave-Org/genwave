// STORY-214 — Taste becomes audible
//
// BDD specification — xUnit (SPEC F83.1, F83.2, F83.3). PLAN T65 carries
// PickResult{Track, IsExploration, FiredRules} into the copywriter prompt. Prompt-content
// assertions follow the F71.8 idiom (assert on the assembled prompt, never on model output) — the
// same MockCompletionsServer + real, unmodified LlmCopyWriter shape STORY-193's
// Story193_PersonaPromptAssemblyAndClock.cs already established for this project.

namespace GenWave.Tts.Tests.Specs;

using Microsoft.Extensions.Time.Testing;
using GenWave.Core.Domain;
using GenWave.Tts.Tests.Fakes;

public static class FeatureTasteBecomesAudible
{
    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    // 2026-07-20 09:41 — a Monday, UTC station-local (same fixed instant STORY-193's
    // ScenarioStationClock already pins, so its correctness is not re-derived here).
    static readonly DateTimeOffset FixedLocalNow = new(2026, 7, 20, 9, 41, 0, TimeSpan.Zero);

    static readonly TasteContext AnyTime = new([], null, null);

    static TasteRule ArtistRule(string artist, double weight = 0.5) =>
        new(new TastePredicate(artist, Genre: null, Tag: null), AnyTime, weight);

    static TasteRule GenreRule(string genre, double weight = 0.3) =>
        new(new TastePredicate(Artist: null, genre, Tag: null), AnyTime, weight);

    static MediaItem PlainTrack(PersonaPickDiagnostics? personaPick = null) =>
        new(
            "m1", "/media/x.mp3", "Astral Plane", default, "Valerie June",
            Album: "The Order of Time", Genre: "Folk", Year: 2017, PersonaPick: personaPick);

    static SegmentRequest LeadInRequest(PersonaPickDiagnostics? personaPick = null) =>
        new(SegmentKind.LeadIn, "af_heart", "GenWave", PlainTrack(personaPick), FixedLocalNow, "test-station");

    // Pairs with LeadInRequest above so a spec can mirror Orchestrator.EnqueuePatterAsync's own
    // shape for one unit: a BackAnnounce for the track just played, immediately followed by a
    // LeadIn for the next one.
    static SegmentRequest BackAnnounceRequest(PersonaPickDiagnostics? personaPick = null) =>
        new(SegmentKind.BackAnnounce, "af_heart", "GenWave", PlainTrack(personaPick), FixedLocalNow, "test-station");

    static LlmCopyWriter BuildWriter(string endpoint) =>
        new(
            new TemplateCopyWriter(new PatterTemplateRenderer()),
            new FakeHttpClientFactory(),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions
            {
                Endpoint = endpoint,
                Model = "test-model",
                TimeoutSeconds = 5,
                MaxCopyChars = 450,
            }),
            new LlmCopyStatusHolder(),
            new FakeActivePersonaAccessor(),
            new CapturingLogger<LlmCopyWriter>(),
            new FakeTimeProvider(FixedLocalNow),
            new LlmCallRecorder(
                new LlmCallRing(new TestOptionsMonitor<LlmOptions>(new LlmOptions())),
                new LlmCallCauseCounters(TimeProvider.System)),
            new FakeDegradationModeReader(), QuirkSpecHarness.DjFlow());

    static string ExtractMessageContent(string body, string role)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        foreach (var message in doc.RootElement.GetProperty("messages").EnumerateArray())
        {
            if (message.GetProperty("role").GetString() == role)
                return message.GetProperty("content").GetString() ?? "";
        }

        return "";
    }

    // ---------------------------------------------------------------------
    // F83.1 — fired rules as optional color, with an anti-repetition posture
    // ---------------------------------------------------------------------

    // ---------------------------------------------------------------------
    // F83.2 — exploration picks: adventurous-choice framing (gh-#270), lead-in
    // only, never rule-attributed
    // ---------------------------------------------------------------------

    public sealed class ScenarioExplorationLampshade : IAsyncLifetime
    {
        // Arrange (T65): an IsExploration pick with zero fired rules.
        static PersonaPickDiagnostics ExplorationPick() =>
            new(PoolSize: 12, TopScores: [0.5, 0.4, 0.3], FiredRules: [], IsExploration: true);

        MockCompletionsServer mock = null!;

        public async Task InitializeAsync() => mock = await MockCompletionsServer.StartAsync();

        public async Task DisposeAsync() => await mock.DisposeAsync();

        [Fact]
        public async Task ThePromptFramesThePickAsAChangeOfPace()
        {
            var writer = BuildWriter(mock.BaseUri.ToString());

            await writer.WriteAsync(LeadInRequest(ExplorationPick()), CancellationToken.None);

            var userContent = ExtractMessageContent(mock.Requests[0].Body, "user");

            // gh-#270: positive your-own-adventurous-choice framing (F83.2)
            Assert.Contains("change of pace for this persona", userContent);
        }

        [Fact]
        public async Task ThePromptCarriesTheExactExamplePhrase()
        {
            var writer = BuildWriter(mock.BaseUri.ToString());

            await writer.WriteAsync(LeadInRequest(ExplorationPick()), CancellationToken.None);

            var userContent = ExtractMessageContent(mock.Requests[0].Body, "user");

            // gh-#270: Dean's chosen example phrase, pinned exactly — small local models parrot
            // the example, so the example must be one we'd be happy to hear on air.
            Assert.Contains("Time for something a little different", userContent);
        }

        [Fact]
        public async Task ThePromptNeverCarriesTheOldNegativeExample()
        {
            var writer = BuildWriter(mock.BaseUri.ToString());

            await writer.WriteAsync(LeadInRequest(ExplorationPick()), CancellationToken.None);

            var userContent = ExtractMessageContent(mock.Requests[0].Body, "user");

            // gh-#270 regression pin: llama3.2:3b aired the old example verbatim (23% of
            // exploration disclaimers) — the negative framing must never reappear in the prompt.
            Assert.DoesNotContain("not my usual", userContent);
        }

        [Fact]
        public async Task TheExplorationNoteRidesTheLeadInOnly()
        {
            // gh-#270: the same exploration pick used to carry the note on BOTH its lead-in and
            // its back-announce (same-track double-disclaim on air). The Kind gate in
            // BuildUserContent mirrors the RequestFulfilled one: lead-in yes, back-announce no.
            var writer = BuildWriter(mock.BaseUri.ToString());
            var samePick = ExplorationPick();

            await writer.WriteAsync(BackAnnounceRequest(samePick), CancellationToken.None);
            await writer.WriteAsync(LeadInRequest(samePick), CancellationToken.None);

            var backAnnounceContent = ExtractMessageContent(mock.Requests[0].Body, "user");
            var leadInContent = ExtractMessageContent(mock.Requests[1].Body, "user");

            Assert.DoesNotContain("Taste note", backAnnounceContent);
            Assert.Contains("Taste note", leadInContent);
        }

        [Fact]
        public async Task ThePromptAttributesNoFiredRule()
        {
            var writer = BuildWriter(mock.BaseUri.ToString());

            await writer.WriteAsync(LeadInRequest(ExplorationPick()), CancellationToken.None);

            var userContent = ExtractMessageContent(mock.Requests[0].Body, "user");

            Assert.DoesNotContain("matches the persona's taste for", userContent);
        }
    }

    // ---------------------------------------------------------------------
    // F83.3 — persona layer off: empty FiredRules, no exploration flag, byte-identical copy
    // ---------------------------------------------------------------------

    public static class SadPathPersonaLayerOff
    {
        // Arrange (T65): persona layer disabled; render copy for a plain pick.

        [Fact]
        public static void TheCopywriterReceivesEmptyFiredRules()
        {
            // Given a persona-off winning candidate: no PersonaRanker pick ever backed this track
            // (SPEC F81.6 — PersonaPick is null for every envelope-only ladder pick, including the
            // common persona-off case), even though a STALE "recently voiced" marker is still sitting
            // around from an earlier persona-ON break.
            var request = LeadInRequest(personaPick: null);
            var staleMarkerFromAnEarlierBreak = new[] { "Valerie June" };

            var userContent = LlmPromptBuilder.BuildUserContent(
                request, "Current date/time (station-local): irrelevant", staleMarkerFromAnEarlierBreak);

            // Then the copywriter reads no fired rules and no exploration flag at all — the stale
            // marker is never consulted once PersonaPick itself is null (F83.3).
            Assert.DoesNotContain("Taste note", userContent);
        }

        [Fact]
        public static async Task ThePromptMatchesPreF82BehaviorByteForByte()
        {
            // regression pin (F83.3): no taste/exploration fragments appear at all
            await using var mock = await MockCompletionsServer.StartAsync();
            var writer = BuildWriter(mock.BaseUri.ToString());

            await writer.WriteAsync(LeadInRequest(personaPick: null), CancellationToken.None);

            var userContent = ExtractMessageContent(mock.Requests[0].Body, "user");

            const string Expected =
                "Station: GenWave\n" +
                "Local time: 2026-07-20 09:41\n" +
                "Current date/time (station-local): Monday, July 20, 2026, 9:41 AM\n" +
                "Segment: lead-in - the track below is about to play next. Announce it as upcoming.\n" +
                "Title: Astral Plane\n" +
                "Artist: Valerie June\n" +
                "Album: The Order of Time\n" +
                "Genre: Folk\n" +
                "Year: 2017";

            Assert.Equal(Expected, userContent);
        }
    }
}
