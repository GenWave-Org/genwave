// gh-#1173 — A saved DJ's preview writes its talk_check row with the DJ's id, and still publishes nothing.
//
// The admin preview sends a request with no persona id and the DJ as an override. The row now names the DJ from the snapshot's
// speaker; an unsaved draft (id 0) stays null. Real writer, real rule book, scripted model.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureAPreviewNamesItsDj
{
    const string Line = "A gentle one for the road, and mind the step on the way out.";

    static RuleFlag? FlagFirstTry(TalkSnapshot snapshot) =>
        snapshot.Attempt == 1 ? new RuleFlag("try again", "say it fresh", "evidence") : null;

    static Persona Dj(long id) => new(id, "Sal", "", "", "", DateTime.UnixEpoch, DateTime.UnixEpoch);

    static async Task<RulesSpecHarness> PreviewAsync(long personaId)
    {
        var harness = new RulesSpecHarness([Line, Line], [new ScriptedJudgingRule("probe", "Probe", FlagFirstTry)]);
        await harness.Writer.WritePreviewAsync(harness.Request with { PersonaId = null }, Dj(personaId), CancellationToken.None);
        return harness;
    }

    // Given a saved DJ, When the owner previews a line the rules flag once
    public sealed class ScenarioASavedDjsPreview
    {
        [Fact]
        public async Task EveryCheckRowNamesTheDj()
        {
            var harness = await PreviewAsync(QuirkSpecHarness.PersonaId);

            Assert.Equal(2, harness.CheckLog.Records.Count);
            Assert.All(harness.CheckLog.Records, record => Assert.Equal(QuirkSpecHarness.PersonaId, record.PersonaId));
        }

        [Fact]
        public async Task NothingIsPublished()
        {
            var harness = await PreviewAsync(QuirkSpecHarness.PersonaId);

            Assert.Empty(harness.Events.Events);
        }
    }

    // Given an unsaved draft (id 0), When the owner previews it
    public sealed class ScenarioAnUnsavedDraftsPreview
    {
        [Fact]
        public async Task TheCheckRowsNameNoDj()
        {
            var harness = await PreviewAsync(0);

            Assert.NotEmpty(harness.CheckLog.Records);
            Assert.All(harness.CheckLog.Records, record => Assert.Null(record.PersonaId));
        }
    }
}
