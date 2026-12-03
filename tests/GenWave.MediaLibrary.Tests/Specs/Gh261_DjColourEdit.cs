// gh-#261 — A DJ has a colour: the store merge (PLAN task 3)
//
// PersonaRepository.MergeCard is the only place the stored card is rewritten. A colour edit sets or clears
// `color` and leaves QuirkRules and Voices exactly as they were; the real round trip runs on Postgres.

using GenWave.Core.Domain;
using GenWave.MediaLibrary.Station;
using Npgsql;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureDjColourEdit
{
    static readonly IReadOnlyList<QuirkRule> Rules = [new QuirkRule("signs off with a pun", MaxPerShift: 1, PerBreakChance: 0.15)];
    static readonly IReadOnlyDictionary<string, string> VoiceMap = new Dictionary<string, string> { ["kokoro"] = "af_heart" };

    static PersonaCard Card(string? color = null) => new(
        PersonaCard.CurrentSchemaVersion, "DJ Nova", "Late-night frequencies.", "Chases pirate signals.",
        ["hums between sentences", "signs off with a pun"],
        new VoiceSpec("kokoro", "af_heart", 1.05, "en"), 0.4, [], [])
    { QuirkRules = Rules, Voices = VoiceMap, Color = color };

    static PersonaDraft Draft(string? color = null, bool clear = false) =>
        new("DJ Nova", Backstory: "", Style: "", Voice: "af_heart", Color: color, ClearColor: clear);

    public sealed class ScenarioAColourEditKeepsTheRestOfTheCard
    {
        [Fact]
        public void SettingItLeavesRulesAndVoicesIntact()
        {
            var merged = PersonaRepository.MergeCard(Card(), Draft(color: "teal"));

            Assert.Equal("teal", merged.Color);
            Assert.Equal(Rules, merged.QuirkRules);
            Assert.Equal(VoiceMap, merged.Voices);
        }

        [Fact]
        public void ClearingItLeavesRulesAndVoicesIntact()
        {
            var merged = PersonaRepository.MergeCard(Card("teal"), Draft(clear: true));

            Assert.Null(merged.Color);
            Assert.Equal(Rules, merged.QuirkRules);
            Assert.Equal(VoiceMap, merged.Voices);
        }

        [Fact]
        public void AnEditThatNamesNoColourLeavesItAlone() =>
            Assert.Equal("teal", PersonaRepository.MergeCard(Card("teal"), Draft()).Color);
    }

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheStoreKeepsRulesAndVoicesThroughAColourEdit(DatabaseFixture db)
    {
        [Fact]
        public async Task TheyReadBackUnchangedAndTheColourSticks()
        {
            await db.ResetStationAsync();
            db.RunFileInContainer(Path.Combine(db.RepoRoot, "db", "11-persona-card-migration.sh"));
            db.RunFileInContainer(Path.Combine(db.RepoRoot, "db", "25-persona-provenance-migration.sh"));
            var source = new Lazy<NpgsqlDataSource>(() => db.StationDataSource);
            var outcome = await new PersonaImportRepository(source).ImportAsync(
                new PersonaImportRequest("dj-nova", LegacyVoice: "af_heart", Card(), "dj-nova"), CancellationToken.None);
            var personaId = Assert.IsType<PersonaImportOutcome.Imported>(outcome).PersonaId;
            var repo = new PersonaRepository(source);

            await repo.UpdateAsync(personaId, Draft(color: "teal"), CancellationToken.None);
            var set = await repo.GetCardByIdAsync(personaId, CancellationToken.None);
            await repo.UpdateAsync(personaId, Draft(clear: true), CancellationToken.None);
            var cleared = await repo.GetCardByIdAsync(personaId, CancellationToken.None);

            Assert.Equal("teal", set?.Color);
            Assert.Equal(Rules, set?.QuirkRules);
            Assert.Equal(VoiceMap, set?.Voices);
            Assert.Null(cleared?.Color);
            Assert.Equal(Rules, cleared?.QuirkRules);
            Assert.Equal(VoiceMap, cleared?.Voices);
        }
    }
}
