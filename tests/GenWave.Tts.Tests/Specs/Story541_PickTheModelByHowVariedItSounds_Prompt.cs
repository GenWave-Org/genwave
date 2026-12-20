// STORY-541 — Pick the model by how varied it sounds (gh-#293 gh-#920 · SPEC F218 · PLAN T695)
// gh-#1169 — The bench tests the prompt that airs
//
// Spans three files; see tests/GenWave.Memory.Tests/Specs/Story541_PickTheModelByHowVariedItSounds_Bench.cs for the map.

using System.Text.Json;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.PatterBench;
using GenWave.TalkRules;
using GenWave.Tts.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace GenWave.Tts.Tests.Specs;

public static class FeaturePickTheModelByHowVariedItSoundsPrompt
{
    const string Reply = "Here comes a real classic, turn it up loud.";

    const string PlainCardJson = """
        {"schemaVersion":1,"name":"Plain Pat","tagline":"Keeps it simple.","soul":"Pat keeps every break short and warm.",
         "quirks":[],"voice":{"engine":"kokoro","voiceId":"am_adam","pace":1.0,"language":"en"},
         "energyDisposition":0.5,"lore":[],"corrections":[]}
        """;

    const string QuirkyCardJson = """
        {"schemaVersion":1,"name":"Quirky Quinn","tagline":"Always a little sideways.","soul":"Quinn loves a good tangent.",
         "quirks":["Says oh baby when a chorus lands.","Counts the seconds of every intro out loud."],
         "voice":{"engine":"kokoro","voiceId":"am_adam","pace":1.0,"language":"en"},
         "energyDisposition":0.5,"lore":[],"corrections":[]}
        """;

    /// <summary>The copy the model returns for break <paramref name="index"/>; a different text per break so an order slip shows.</summary>
    static string CopyFor(int index) => $"Copy number {index + 1} rolls right into this one.";

    sealed record Prompts(string System, string User);

    /// <summary>Runs the bench in-process for <paramref name="breaks"/> breaks of the card and returns the prompt it posted for each.</summary>
    static async Task<IReadOnlyList<Prompts>> BenchPromptsAsync(string cardJson, int breaks)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"patterbench-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "card.persona.json"), cardJson);
            var handler = new CannedChatHandler(CopyFor);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            await Cli.RunAsync(
                ["--endpoint", "http://fake.test:11434", "--models", "m", "--personas", "card", "-n", breaks.ToString(),
                 "--out", Path.Combine(directory, "report.md")],
                stdout, stderr, handler, new FakeTimeProvider(), directory);
            return handler.ChatBodies.Select(body =>
            {
                var messages = JsonDocument.Parse(body).RootElement.GetProperty("messages");
                return new Prompts(messages[0].GetProperty("content").GetString() ?? "", messages[1].GetProperty("content").GetString() ?? "");
            }).ToList();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// The prompt the real writer sends for the last of <paramref name="breaks"/> breaks of the card: the production rule set
    /// (AddTalkRules) over this project's fakes, the bench's earlier copies in the utterance store with the bench's timestamps and shift,
    /// and one seeded random behind the self-name roll and the quirk pick, as in the bench. Memory is off, as in the bench.
    /// </summary>
    static async Task<Prompts> AiredLastBreakAsync(string cardJson, int breaks)
    {
        var card = PersonaCardSerializer.Deserialize(cardJson) ?? throw new InvalidOperationException("The card did not parse.");
        var random = new Random(BenchFixtures.Seed);
        var cards = new FakePersonaCardByIdSource();
        cards.Add(1, card);
        var noMemory = new NoMemoryForRules();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IPersonaStore>(new FakePersonaRoster(card.Name));
        services.AddSingleton<IPersonaCardByIdSource>(cards);
        services.AddSingleton<ILlmContextWindow>(new FixedContextWindow(MemoryBudget.Off));
        services.AddSingleton<IBreakCallbacks>(noMemory);
        services.AddSingleton<IMemoryRecallSource>(noMemory);
        services.AddSingleton<IShowFlavorLineSource>(NoOpShowFlavorLineSource.Instance);
        services.AddSingleton<ISelfNameRoll>(new SeededRoll(random));
        services.AddSingleton<ITaglineLedger, TaglineLedger>();
        services.AddSingleton<IQuirkSelector>(new QuirkSelector(new RecordingQuirkLedger(), random));
        services.AddTalkRules();
        var book = services.BuildServiceProvider().GetRequiredService<TalkRuleBook>();

        var shift = ShiftKey.Unscheduled(1, DateOnly.FromDateTime(BenchFixtures.LocalNow.Date));
        var store = new RecordingUtteranceStore();
        var systems = new List<string>();
        var users = new List<string>();
        var writer = new LlmCopyWriter(
            new TemplateCopyWriter(new PatterTemplateRenderer()),
            QuirkSpecHarness.ScriptedHttp(users, [Reply], systems),
            new TestOptionsMonitor<LlmOptions>(new LlmOptions { Endpoint = "http://fake-llm.local", Model = "m" }),
            new LlmCopyStatusHolder(), new FakeActivePersonaAccessor { Card = card },
            NullLogger<LlmCopyWriter>.Instance, new FakeTimeProvider(BenchFixtures.LocalNow),
            QuirkSpecHarness.NewRecorder(), new FakeDegradationModeReader(),
            new DjLineRulesFlow(
                new DjLineSnapshotSource(new EveryoneAudience(), new TaglineLedger()), book, new EmptyTalkWordList(),
                new RecordingTalkCheckLog(), new RecordingStationEventSink(), NullLogger<DjLineRulesFlow>.Instance),
            utteranceStore: store,
            stationClock: new FakeStationClockProvider(BenchFixtures.LocalNow));

        var firstPostOfLastBreak = 0;
        for (var i = 0; i < breaks; i++)
        {
            if (i == breaks - 1)
            {
                // The bench's earlier copies, newest first, written a break apart (see AiredPromptShaper).
                store.Seeded.AddRange(Enumerable.Range(0, breaks - 1).Reverse().Select(index => new UtteranceEntry(
                    index + 1, 1, null, UtteranceKind.Patter, nameof(SegmentKind.LeadIn), shift, CopyFor(index), false,
                    BenchFixtures.LocalNow - TimeSpan.FromMinutes(4) * (breaks - 1 - index), null)));
                firstPostOfLastBreak = users.Count;
            }

            var request = BenchFixtures.RequestFor(i, card.Name) with { PersonaId = 1, ShiftKeyText = shift.ToString() };
            await writer.WriteAsync(request, CancellationToken.None);
        }

        return new Prompts(systems[firstPostOfLastBreak], users[firstPostOfLastBreak]);
    }

    sealed class SeededRoll(Random random) : ISelfNameRoll
    {
        public bool Rolls() => random.NextDouble() < LlmPromptBuilder.SelfNameMentionProbability;
    }

    sealed class EveryoneAudience : IAudiencePostureProvider
    {
        public AudiencePosture Current => AudiencePosture.Everyone;
    }

    // AC2 — the real prompt: the prompt that airs (gh-#1169)
    // entry point: Cli.RunAsync (the prompt it posts) vs LlmCopyWriter.WriteAsync (the prompt it airs)
    public sealed class ScenarioTheRealPrompt : IAsyncLifetime
    {
        // Given a persona card and the fixture track list
        // When  a break prompt is built
        Prompts bench = new("", "");
        Prompts aired = new("", "");

        public async Task InitializeAsync()
        {
            bench = Assert.Single(await BenchPromptsAsync(PlainCardJson, 1));
            aired = await AiredLastBreakAsync(PlainCardJson, 1);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheSystemPromptIsByteEqualToTheOneTheWriterAirs() => Assert.Equal(aired.System, bench.System);

        [Fact]
        public void TheUserPromptIsByteEqualToTheOneTheWriterAirs() => Assert.Equal(aired.User, bench.User);

        [Fact]
        public void TheSystemPromptCarriesTheForThisBreakSection() => Assert.Contains(TalkShaping.ForThisBreakHeading, bench.System);
    }

    // AC2 — a later break: the bench's earlier copies, recent rows and quirk pick match the writer's (gh-#1169)
    // entry point: Cli.RunAsync (the prompt it posts) vs LlmCopyWriter.WriteAsync (the prompt it airs)
    public sealed class ScenarioALaterBreakOfADjWithQuirks : IAsyncLifetime
    {
        // Given a card with quirks and a run of three breaks, so the third has two earlier copies
        // When  the third break's prompt is built by the bench and by the writer over the same earlier copies
        const int Breaks = 3;
        Prompts bench = new("", "");
        Prompts aired = new("", "");

        public async Task InitializeAsync()
        {
            bench = (await BenchPromptsAsync(QuirkyCardJson, Breaks))[Breaks - 1];
            aired = await AiredLastBreakAsync(QuirkyCardJson, Breaks);
        }

        public Task DisposeAsync() => Task.CompletedTask;

        [Fact]
        public void TheSystemPromptIsByteEqualToTheOneTheWriterAirs() => Assert.Equal(aired.System, bench.System);

        [Fact]
        public void TheUserPromptIsByteEqualToTheOneTheWriterAirs() => Assert.Equal(aired.User, bench.User);

        [Fact]
        public void TheSystemPromptHoldsAQuirkFromTheCard() => Assert.Contains("Counts the seconds of every intro out loud.", bench.System);

        [Fact]
        public void TheSystemPromptHoldsTheFirstCopy() => Assert.Contains(CopyFor(0), bench.System);

        [Fact]
        public void TheSystemPromptHoldsTheSecondCopy() => Assert.Contains(CopyFor(1), bench.System);

        // The writer's recent-lines block lists the newest copy first. A missing copy gives IndexOf -1 and would
        // pass here: TheSystemPromptHoldsTheSecondCopy is what proves the copy is there.
        [Fact]
        public void TheNewerCopyComesBeforeTheOlderOne() =>
            Assert.True(bench.System.IndexOf(CopyFor(1), StringComparison.Ordinal) < bench.System.IndexOf(CopyFor(0), StringComparison.Ordinal));
    }

    // AC2 — a shaper that fails is loud (gh-#1169)
    // entry point: AiredPromptShaper.ComposeAsync (what BenchRunner calls for every break)
    public sealed class ScenarioARuleThatCannotShape
    {
        // Given a rule that throws when it shapes
        // When  the bench composes a break
        [Fact]
        public async Task TheBenchStopsAndNamesTheRule()
        {
            var card = PersonaCardSerializer.Deserialize(PlainCardJson) ?? throw new InvalidOperationException("The card did not parse.");
            var shaper = new AiredPromptShaper(card, new Random(BenchFixtures.Seed), services => services.AddSingleton<ITalkRule, ThrowingShaper>());

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                shaper.ComposeAsync(BenchFixtures.RequestFor(0, card.Name), [], 450, CancellationToken.None));

            Assert.Contains(ThrowingShaper.RuleId, error.Message);
        }

        sealed class ThrowingShaper : IShapingTalkRule
        {
            public const string RuleId = "spec-shaper-throws";

            public string Id => RuleId;

            public TalkKinds CanCover => TalkKinds.DjLine;

            public TalkKinds OnByDefault => TalkKinds.DjLine;

            public TalkRuleDescription Describe() => new("Throwing shaper", "Always throws.", "A spec rule.", "Any line.");

            public ValueTask<RuleShaping?> ShapeAsync(TalkSnapshot before, CancellationToken ct) =>
                throw new InvalidOperationException("spec shaper failure");
        }
    }
}
