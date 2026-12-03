namespace GenWave.Tts.Tests.Specs;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

// gh-#482: corrections, pronunciations and pace come from ONE read of the active card per staleness window,
// so a persona flip can't land between them and a render can't wear one DJ's corrections at another DJ's pace.
public static class FeatureOneCardRead
{
    static PersonaCard Card(string name, string from, string word, double pace) =>
        new(
            SchemaVersion: 1, Name: name, Tagline: "t", Soul: "s", Quirks: [],
            Voice: new VoiceSpec(Engine: "", VoiceId: "af_heart", Pace: pace, Language: "en"),
            EnergyDisposition: 0, Lore: [],
            Corrections: [new PersonaCorrection(from, from + "-said")],
            Pronunciations: [new PronunciationRule(word, word, "ɪpə")]);

    static readonly PersonaCard Ava = Card("Ava", "AVA", "Avalon", 0.9);
    static readonly PersonaCard Bo = Card("Bo", "BO", "Boston", 1.2);

    /// <summary>Answers each read with the next card in line and counts the reads.</summary>
    sealed class SequenceAccessor(params PersonaCard?[] cards) : IActivePersonaAccessor
    {
        public int Reads { get; private set; }

        public Task<Persona?> ResolveAsync(CancellationToken ct) => Task.FromResult<Persona?>(null);

        public Task<PersonaCard?> ResolveCardAsync(CancellationToken ct) =>
            Task.FromResult(cards[Math.Min(Reads++, cards.Length - 1)]);
    }

    sealed record Views(
        ActivePersonaCorrectionsCache Corrections, ActivePersonaPronunciationRulesCache Pronunciations, ActivePersonaPaceCache Pace)
    {
        public async Task RefreshLikeARenderAsync()
        {
            await Corrections.RefreshIfStaleAsync(CancellationToken.None);
            await Pronunciations.RefreshIfStaleAsync(CancellationToken.None);
            await Pace.RefreshIfStaleAsync(CancellationToken.None);
        }

        public (string Correction, string Rule, double Pace) Seen =>
            (Corrections.Current.Single().From, Pronunciations.Current.Single().Pattern, Pace.Current);
    }

    static Views Over(ActivePersonaCardCache card) =>
        new(new(card), new(card), new(card, NullLogger<ActivePersonaPaceCache>.Instance));

    public sealed class ScenarioOneRenderOneRead
    {
        [Fact]
        public async Task TheThreeViewsShareOneRead()
        {
            var accessor = new SequenceAccessor(Ava);
            await Over(new ActivePersonaCardCache(accessor, new FakeTimeProvider())).RefreshLikeARenderAsync();
            Assert.Equal(1, accessor.Reads);
        }

        [Fact]
        public async Task AFlipBetweenTheRefreshesCannotMixTwoDjs()
        {
            // Read 1 sees Ava; any later read would see Bo. Before #482 the second and third refresh read again.
            var views = Over(new ActivePersonaCardCache(new SequenceAccessor(Ava, Bo), new FakeTimeProvider()));
            await views.RefreshLikeARenderAsync();
            Assert.Equal(("AVA", "Avalon", 0.9), views.Seen);
        }

        [Fact]
        public async Task AfterTheWindowAllThreeMoveTogether()
        {
            var clock = new FakeTimeProvider();
            var views = Over(new ActivePersonaCardCache(new SequenceAccessor(Ava, Bo), clock));
            await views.RefreshLikeARenderAsync();

            clock.Advance(ActivePersonaCardCache.StalenessBound);
            await views.Pace.RefreshIfStaleAsync(CancellationToken.None); // any one view's refresh moves all three

            Assert.Equal(("BO", "Boston", 1.2), views.Seen);
        }

        [Fact]
        public async Task TheContentHashesFollowTheCard()
        {
            var clock = new FakeTimeProvider();
            var views = Over(new ActivePersonaCardCache(new SequenceAccessor(Ava, Bo), clock));
            await views.RefreshLikeARenderAsync();
            var (corrections, rules) = (views.Corrections.ContentHash, views.Pronunciations.ContentHash);

            clock.Advance(ActivePersonaCardCache.StalenessBound);
            await views.RefreshLikeARenderAsync();

            Assert.NotEqual(corrections, views.Corrections.ContentHash);
            Assert.NotEqual(rules, views.Pronunciations.ContentHash);
        }
    }

    public sealed class ScenarioTheStationWiring
    {
        [Fact]
        public async Task TheRegisteredViewsShareOneCardCache()
        {
            var accessor = new SequenceAccessor(Ava);
            var services = new ServiceCollection()
                .AddLogging()
                .AddGenWaveTts(new ConfigurationBuilder().Build())
                .AddSingleton<IActivePersonaAccessor>(accessor)
                .BuildServiceProvider();

            await new Views(
                services.GetRequiredService<ActivePersonaCorrectionsCache>(),
                services.GetRequiredService<ActivePersonaPronunciationRulesCache>(),
                services.GetRequiredService<ActivePersonaPaceCache>()).RefreshLikeARenderAsync();

            Assert.Equal(1, accessor.Reads);
        }
    }
}
