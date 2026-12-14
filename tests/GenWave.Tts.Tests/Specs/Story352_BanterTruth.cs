// STORY-352 — Banter stays fictional, never false (SPEC F138.6, F127.4 as amended · PLAN T333)
//
// BDD specification — xUnit, LIVE as of T333. Drives the REAL CrosstalkScriptWriter through a
// scripted completions server (Story326_BoothWritesForTwo's own writer-harness idiom), never
// CopyClaims/CrosstalkScriptParser in isolation, so the actual T333 wiring is what is under test.
//
// The ruling (Dean, 2026-08-20): real-world verifiables are forbidden — frequency/call-sign
// shapes, dates, weather words, clock lies — and mechanically enforced through F127.4's
// fail-closed discard. Fictional lore (recurring characters, running gags, station
// mythology) is explicitly ALLOWED: invented characters are good radio. Real geography is
// prompt-clause-only — a checker cannot know real places from invented ones (F138.6 says
// so honestly instead of pretending).

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.Tts.Tests.Fakes;

public static class FeatureBanterTruth
{
    // ── Shared fixtures ─────────────────────────────────────────────────────

    static readonly PersonaCard HostCard = MakeCard(
        "Neon Nightowl", "Neon Nightowl spins moody late-night sets deep into the small hours.");

    static readonly PersonaCard NeighborCard = MakeCard(
        "Daybreak Dana", "Daybreak Dana brings bright upbeat energy straight off the morning show.");

    // A fixed Monday noon (verified: 2026-08-17 is a Monday) — every clock-claim fixture below is
    // written against this ONE known instant, mirroring Story351_ClockClaimsGate's own
    // FixedStationLocalNow idiom, so "Friday" is a known, assertable violation rather than
    // whatever day the machine running the test happens to land on.
    static readonly DateTimeOffset FixedStationLocalNow = new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);

    static readonly string FrequencyShapeReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: Did you catch us at 98.7 FM last night.",
        $"{CrosstalkScriptParser.NeighborTag}: Every single time I tune in.",
        $"{CrosstalkScriptParser.HostTag}: That is the spirit right there.",
    });

    // The task-pinned edge (PLAN T333 review round 1, probe-proven F1): a real FM frequency spoken
    // as a bare INTEGER, no decimal point — real FM frequencies are commonly said this way, and a
    // decimal-required rule let this class of claim through as a false PASS (the exact F138.6 harm:
    // an airable fabricated broadcast fact).
    static readonly string IntegerFrequencyShapeReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: Radio 101 FM keeps us on the air every day.",
        $"{CrosstalkScriptParser.NeighborTag}: That is the frequency that never lets me down.",
        $"{CrosstalkScriptParser.HostTag}: Long may it broadcast.",
    });

    static readonly string CallSignShapeReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: Tune into KXRT for more of this energy.",
        $"{CrosstalkScriptParser.NeighborTag}: That station never lets me down.",
        $"{CrosstalkScriptParser.HostTag}: KXRT is the name everyone remembers.",
    });

    static readonly string WeatherShapeReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: It is so sunny outside for the drive today.",
        $"{CrosstalkScriptParser.NeighborTag}: Perfect for a road trip playlist.",
        $"{CrosstalkScriptParser.HostTag}: Let us keep the good vibes rolling.",
    });

    static readonly string DateShapeReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: Mark your calendars for August 20 because it is a big one.",
        $"{CrosstalkScriptParser.NeighborTag}: I already circled it in red.",
        $"{CrosstalkScriptParser.HostTag}: See you all right here when it comes around.",
    });

    static readonly string ClockLieReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: Happy Friday to everyone listening in.",
        $"{CrosstalkScriptParser.NeighborTag}: Best day of the week hands down.",
        $"{CrosstalkScriptParser.HostTag}: Let us make it count together.",
    });

    // A recurring invented character plus a running gag — no real frequency, call sign, place,
    // weather, or date anywhere, and no clock claim either (SPEC F138.6's "fictional lore passes
    // untouched" half).
    static readonly string FictionalLoreReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: Is Gary the Ghost DJ still haunting the night shift again.",
        $"{CrosstalkScriptParser.NeighborTag}: Gary never skips his overnight howl before sign off.",
        $"{CrosstalkScriptParser.HostTag}: Somewhere out there Gary is smiling right now.",
    });

    // The task-pinned edge: a TIME reference shaped just like a frequency claim ("digit space AM")
    // must never trip the frequency shape — only a 3-4 digit AM frequency does (see
    // CrosstalkScriptParser.FrequencyRx's own remarks).
    static readonly string NineAmReply = string.Join('\n', new[]
    {
        $"{CrosstalkScriptParser.HostTag}: We're back on the air again at 9 AM sharp.",
        $"{CrosstalkScriptParser.NeighborTag}: Set an alarm because I will be listening.",
        $"{CrosstalkScriptParser.HostTag}: That is exactly the plan for both of us.",
    });

    static PersonaCard MakeCard(string name, string soul) =>
        new(PersonaCard.CurrentSchemaVersion, name, Tagline: "", soul, Quirks: [],
            new VoiceSpec("kokoro", "af_heart", 1.0, "en"), EnergyDisposition: 0, Lore: [], Corrections: []);

    static CrosstalkExchangeRequest Request() =>
        new(HostCard, NeighborCard, "GenWave", ShowName: "Night Shift", Daypart: "late night",
            StationLocalNow: FixedStationLocalNow);

    /// <summary>Mirrors Story326_BoothWritesForTwo's own BuildWriterWithRingAndLogger idiom — the
    /// house crosstalk-writer spec harness, driving the REAL CrosstalkScriptWriter end to end.</summary>
    static CrosstalkScriptWriter BuildWriter(string endpoint)
    {
        var ring = new LlmCallRing(new TestOptionsMonitor<LlmOptions>(new LlmOptions()));
        return new CrosstalkScriptWriter(
            new FakeHttpClientFactory(),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions
            {
                Endpoint = endpoint,
                Model = "test-model",
                TimeoutSeconds = 5,
                MaxCopyChars = 300,
            }),
            new TestOptionsMonitor<CrosstalkOptions>(new CrosstalkOptions()),
            new LlmCallRecorder(ring, new LlmCallCauseCounters(TimeProvider.System)),
            new FakeDegradationModeReader(),
            new CapturingLogger<CrosstalkScriptWriter>(),
            TimeProvider.System, QuirkSpecHarness.ChatFlow());
    }

    static string ExtractSystemPrompt(string body)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        foreach (var message in doc.RootElement.GetProperty("messages").EnumerateArray())
        {
            if (message.GetProperty("role").GetString() == "system")
                return message.GetProperty("content").GetString() ?? "";
        }

        return "";
    }

    // ── Verifiables discard the script ─────────────────────────────────────

    // ── Fictional lore passes ───────────────────────────────────────────────

    // ── The ratified target ─────────────────────────────────────────────────

    public static class ScenarioTheRatifiedTarget
    {
        [Fact]
        public static void The_duration_default_is_fifty_seconds() =>
            // With no override, Crosstalk:DurationTargetSeconds reads 50 (F127.4 as amended,
            // ratified from two days of live convergence — the 25s paper-audition posture retires).
            Assert.Equal(50, new CrosstalkOptions().DurationTargetSeconds);
    }

    // ── Edge pins (PLAN T333 review guidance) ───────────────────────────────

}
