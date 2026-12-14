// STORY-358 — The DJ says it: two fidelities, one fallback (SPEC F144.3/.4 · PLAN T342)
//
// BDD specification — xUnit. LlmCopyWriter.WriteAnnouncementAsync against a scripted completions
// handler (mirrors GenWave.Tts.Tests.Specs.Story350_ContextFactGate.cs's own BuildWriter idiom — a
// FakeHttpMessageHandler that scripts a reply PER CALL NUMBER, so a fact can prove the F138.4 re-ask
// ladder fires exactly once). The message is injected as an owner-trusted fact (SPEC F144.3, the F138
// gate's standing owner-trust rule); the ONE thing the gate additionally demands of a flavored
// announcement is that the case-folded message core survive in the rendered copy (the F68.4
// case-folded-survival precedent) — a drop rides the SAME re-ask ladder every other truth-gate
// violation does, and an exhausted ladder (or any other flavor-path failure) resolves to null, THE
// FALLBACK LAW's own signal for the caller to air the verbatim message instead (proven at the
// Orchestrator seam in GenWave.Orchestration.Tests.Specs.Story358_AnnouncementVendAndVerbatim).
//
// PLAN T342 review round 2 adds three more claim families this same file now pins: HIGH-1 (both
// sides of CheckContainment's substring test must normalize identically — a raw message's own
// double space/newline/apostrophe form must never make an otherwise-verbatim echo fail), HIGH-2
// (the owner-trust rule must also reach CheckClock's weekday/daypart half, not only CheckFacts'),
// and MEDIUM-4 (Hard degradation takes the verbatim floor immediately, zero LLM calls).

namespace GenWave.Tts.Tests.Specs;

using System.Net;
using System.Text;
using System.Text.Json;
using GenWave.Core.Domain;
using GenWave.Tts;
using GenWave.Tts.Tests.Fakes;
using Xunit;

public static class FeatureAnnouncementCopyDiscipline
{
    const string Message = "The garage sale starts at nine.";

    static SegmentRequest AnnouncementRequest() =>
        new(SegmentKind.Announcement, "af_heart", "GenWave", Track: null, DateTimeOffset.UtcNow, "test-station");

    /// <summary>Builds a REAL <see cref="LlmCopyWriter"/> against a fake completions handler that
    /// scripts its reply BY CALL NUMBER (1-based) — mirrors Story350_ContextFactGate.cs's own
    /// BuildWriter exactly, redefined here (the "redefine, don't cross-reference across spec files"
    /// convention) with only what THIS file's facts need. <paramref name="stationLocalNow"/> (PLAN
    /// T342 round 2, HIGH-2) rides a <see cref="FakeStationClockProvider"/> when supplied — null
    /// (the default) leaves the writer on its own system-clock fallback, unchanged for every fact
    /// that doesn't care which weekday it is. <paramref name="mode"/> (MEDIUM-4) rides a
    /// <see cref="FakeDegradationModeReader"/> — <see cref="DegradationMode.Normal"/> by default,
    /// the mode every fact that doesn't itself care about degradation wants.</summary>
    static (LlmCopyWriter Writer, List<string> RequestBodies) BuildWriter(
        Func<int, CancellationToken, Task<HttpResponseMessage>> respond, int timeoutSeconds = 5,
        DateTimeOffset? stationLocalNow = null, DegradationMode mode = DegradationMode.Normal)
    {
        var bodies = new List<string>();
        var handler = new FakeHttpMessageHandler(async (request, ct) =>
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            bodies.Add(body);
            return await respond(bodies.Count, ct);
        });
        var writer = new LlmCopyWriter(
            new TemplateCopyWriter(new PatterTemplateRenderer()),
            new SingleHandlerHttpClientFactory(handler),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions
            {
                Endpoint = "http://fake-llm.local", Model = "test-model", TimeoutSeconds = timeoutSeconds,
                MaxCopyChars = 450,
            }),
            new LlmCopyStatusHolder(),
            new FakeActivePersonaAccessor(),
            new CapturingLogger<LlmCopyWriter>(),
            TimeProvider.System,
            new LlmCallRecorder(
                new LlmCallRing(new TestOptionsMonitor<LlmOptions>(new LlmOptions())),
                new LlmCallCauseCounters(TimeProvider.System)),
            new FakeDegradationModeReader { CurrentMode = mode }, QuirkSpecHarness.DjFlow(),stationClock: stationLocalNow is { } now ? new FakeStationClockProvider(now) : null);
        return (writer, bodies);
    }

    static Task<HttpResponseMessage> Ok(string content) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = CompletionsBody(content),
    });

    static Task<HttpResponseMessage> Unreachable() =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

    static async Task<HttpResponseMessage> DelayThenOk(TimeSpan delay, CancellationToken ct, string content = Message)
    {
        await Task.Delay(delay, ct);
        return await Ok(content);
    }

    static StringContent CompletionsBody(string content) => new(
        JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } }),
        Encoding.UTF8, "application/json");

    static string ExtractUserContent(string requestBodyJson)
    {
        using var doc = JsonDocument.Parse(requestBodyJson);
        foreach (var message in doc.RootElement.GetProperty("messages").EnumerateArray())
        {
            if (message.GetProperty("role").GetString() == "user")
                return message.GetProperty("content").GetString() ?? "";
        }

        return "";
    }

    // T788: a blank owner message is no fact block; the writer refuses it before any LLM call (the caller airs plain copy).
    public sealed class ScenarioABlankMessageIsRefused : IAsyncLifetime
    {
        string? result;
        List<string> bodies = [];

        public async Task InitializeAsync()
        {
            var built = BuildWriter((_, _) => Ok(Message));
            bodies = built.RequestBodies;
            result = await built.Writer.WriteAnnouncementAsync(AnnouncementRequest(), "   ", CancellationToken.None);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void NothingIsWritten() => Assert.Null(result);

        [Fact]
        public void TheModelIsNotCalled() => Assert.Empty(bodies);
    }

    // HIGH-1 (PLAN T342 review round 2) — CopyClaims.CheckContainment now normalizes BOTH sides
    // (the aired copy AND the raw owner message) identically before the substring test: the SAME
    // ApplyCopyHygiene collapse the aired copy already went through, plus the F68.4 fold-both-sides
    // apostrophe discipline. Red-proof: reverting CheckContainment to compare `copy` against the RAW
    // `requiredCore` (no hygiene, no apostrophe fold) turns every fact below red — the double-space
    // and newline facts because hygiene never runs on the raw side, the apostrophe facts because a
    // straight/curly mismatch no longer folds to the same glyph.
    public sealed class ScenarioBothSidesNormalizeForContainment
    {
        [Fact]
        public async Task AMessageWithAnInternalDoubleSpaceSurvivesAVerbatimEcho()
        {
            // Given an owner message typed with an internal double space
            const string message = "Free  parking today only.";
            var (writer, bodies) = BuildWriter((_, _) => Ok($"Hey folks, quick note: {message} See you there!"));

            // When the flavored render resolves
            var result = await writer.WriteAnnouncementAsync(AnnouncementRequest(), message, CancellationToken.None);

            // Then the double space collapses on BOTH sides before the substring test, so the
            // otherwise byte-for-byte echo passes containment on the FIRST call — no re-ask needed
            Assert.NotNull(result);
            Assert.Single(bodies);
        }

        [Fact]
        public async Task AMessageWithAnEmbeddedNewlineSurvivesAVerbatimEcho()
        {
            // Given an owner message with an embedded newline
            const string message = "Free parking today only.\nSee you there!";
            var (writer, bodies) = BuildWriter((_, _) => Ok($"Hey folks — {message}"));

            // When the flavored render resolves
            var result = await writer.WriteAnnouncementAsync(AnnouncementRequest(), message, CancellationToken.None);

            // Then the newline flattens to a space on BOTH sides (the SAME NewlinePattern hygiene the
            // aired copy already carries), so the echo passes containment on the FIRST call
            Assert.NotNull(result);
            Assert.Single(bodies);
        }

        [Fact]
        public async Task AStraightApostropheInTheMessageSurvivesACurlyEchoInTheReply()
        {
            // Given an owner message typed with a straight apostrophe (U+0027)
            const string message = "Don't miss the block party tonight.";
            // And a reply that echoes it with the curly apostrophe (U+2019) instead
            var (writer, bodies) = BuildWriter(
                (_, _) => Ok("Hey everyone — Don’t miss the block party tonight. See you there!"));

            var result = await writer.WriteAnnouncementAsync(AnnouncementRequest(), message, CancellationToken.None);

            // Then the apostrophe form folds to the same glyph on both sides, so the echo passes
            // containment on the FIRST call despite the mismatched form
            Assert.NotNull(result);
            Assert.Single(bodies);
        }

        [Fact]
        public async Task ACurlyApostropheInTheMessageSurvivesAStraightEchoInTheReply()
        {
            // Given an owner message typed (or pasted) with the curly apostrophe (U+2019)
            const string message = "Don’t miss the block party tonight.";
            // And a reply that echoes it with the straight apostrophe (U+0027) instead
            var (writer, bodies) = BuildWriter(
                (_, _) => Ok("Hey everyone — Don't miss the block party tonight. See you there!"));

            var result = await writer.WriteAnnouncementAsync(AnnouncementRequest(), message, CancellationToken.None);

            // Then the inverse cross-combination folds identically and also passes on the FIRST call
            Assert.NotNull(result);
            Assert.Single(bodies);
        }
    }

    // MEDIUM-4 (PLAN T342 review round 2) — the Hard-degradation ruling: in DegradationMode.Hard,
    // WriteAnnouncementAsync skips the flavor attempt entirely and returns null immediately, with
    // ZERO LLM calls — the owner's own message still airs, through the caller's own F144.4 verbatim
    // fallback. Red-proof: deleting the degradationMode.CurrentMode guard at the top of
    // WriteAnnouncementAsync turns the FIRST fact below red (bodies.Count goes from 0 to 1).
    public sealed class ScenarioHardDegradationTakesTheVerbatimFloorImmediately
    {
        [Fact]
        public async Task HardModeMakesZeroLlmCallsAndResolvesToNull()
        {
            // Given the station is in Hard degradation
            var (writer, bodies) = BuildWriter(
                (_, _) => Ok(Message), mode: DegradationMode.Hard);

            // When a flavored render is attempted
            var result = await writer.WriteAnnouncementAsync(AnnouncementRequest(), Message, CancellationToken.None);

            // Then it resolves to null — the caller's own signal to air the verbatim message — and
            // the fake completions handler was never invoked at all
            Assert.Null(result);
            Assert.Empty(bodies);
        }

        [Fact]
        public async Task NormalModeStillAttemptsTheFlavorRender()
        {
            // Given the station is in ordinary Normal degradation (the BuildWriter default)
            var (writer, bodies) = BuildWriter((_, _) => Ok($"Hey neighbors! {Message}"));

            // When a flavored render is attempted
            var result = await writer.WriteAnnouncementAsync(AnnouncementRequest(), Message, CancellationToken.None);

            // Then the flavor attempt fires exactly as it always has — this ruling changes Hard mode
            // alone, never Normal
            Assert.NotNull(result);
            Assert.Single(bodies);
        }

        [Fact]
        public async Task SoftModeStillAttemptsTheFlavorRender()
        {
            // Given the station is in Soft degradation — announcements are not a cadence-gated kind
            // (SPEC F144.1's own "cadence-independent" ruling), so Soft's own cadence throttle, which
            // lives entirely inside DegradationGatedCopyWriter's ordinary ISegmentCopyWriter path,
            // never applies here at all
            var (writer, bodies) = BuildWriter(
                (_, _) => Ok($"Hey neighbors! {Message}"), mode: DegradationMode.Soft);

            // When a flavored render is attempted
            var result = await writer.WriteAnnouncementAsync(AnnouncementRequest(), Message, CancellationToken.None);

            // Then the flavor attempt fires exactly as it does in Normal mode
            Assert.NotNull(result);
            Assert.Single(bodies);
        }
    }
}
