// gh-#1172 — The DJ prompt's Year line shows the track's original release year when the catalog knows it, else the tag year.
//
// The writer reads the original year once per render and the prompt (both attempts) reuses it. Real writer, scripted model.

namespace GenWave.Tts.Tests.Specs;

using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Tts.Tests.Fakes;

public static class FeatureThePromptSaysTheOriginalYear
{
    const string Line = "A gentle one for the road, and mind the step on the way out.";

    sealed class CountingReader(int? year) : IOriginalYearReader
    {
        public int Calls { get; private set; }

        public Task<int?> ReadOriginalYearAsync(string mediaId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(year);
        }
    }

    static SegmentRequest RequestWithTagYear(int? tagYear)
    {
        var baseRequest = QuirkSpecHarness.Request(ShiftKey.Unscheduled(QuirkSpecHarness.PersonaId, new DateOnly(2026, 11, 16)).ToString());
        return baseRequest with { Track = baseRequest.Track is { } track ? track with { Year = tagYear } : null };
    }

    static async Task<(RulesSpecHarness Harness, CountingReader Reader)> RenderAsync(
        int? tagYear, int? originalYear, string[]? replies = null, ITalkRule? rule = null)
    {
        var reader = new CountingReader(originalYear);
        var harness = new RulesSpecHarness(
            replies ?? [Line], [rule ?? new ScriptedJudgingRule("probe", "Probe", _ => null)],
            request: RequestWithTagYear(tagYear), originalYearReader: reader);
        await harness.WriteAsync();
        return (harness, reader);
    }

    // Given a tag year that differs from the original year
    public sealed class ScenarioTheYearsDiffer
    {
        [Fact]
        public async Task ThePromptSaysTheOriginalYearOnly()
        {
            var (harness, _) = await RenderAsync(tagYear: 2008, originalYear: 1971);

            var prompt = Assert.Single(harness.UserPrompts);
            Assert.Contains("Year: 1971", prompt);
            Assert.DoesNotContain("Year: 2008", prompt);
        }
    }

    // Given no original year
    public sealed class ScenarioNoOriginalYear
    {
        [Fact]
        public async Task ThePromptSaysTheTagYear()
        {
            var (harness, _) = await RenderAsync(tagYear: 2008, originalYear: null);

            Assert.Contains("Year: 2008", Assert.Single(harness.UserPrompts));
        }
    }

    // Given no tag year but an original year
    public sealed class ScenarioNoTagYear
    {
        [Fact]
        public async Task ThePromptSaysTheOriginalYear()
        {
            var (harness, _) = await RenderAsync(tagYear: null, originalYear: 1971);

            Assert.Contains("Year: 1971", Assert.Single(harness.UserPrompts));
        }
    }

    // Given the first attempt is flagged, so the line is re-asked
    public sealed class ScenarioTheLineIsReAsked
    {
        [Fact]
        public async Task TheReAskPromptStillSaysTheOriginalYear()
        {
            var flagOnce = 0;
            var rule = new ScriptedJudgingRule(
                "probe", "Probe", _ => flagOnce++ == 0 ? new RuleFlag("probe", "ask again", "evidence") : null);

            var (harness, _) = await RenderAsync(2008, 1971, [Line, Line + " Again."], rule);

            Assert.Equal(2, harness.UserPrompts.Count);
            Assert.All(harness.UserPrompts, p => Assert.Contains("Year: 1971", p));
        }
    }

    // Given a render that asks the model twice
    public sealed class ScenarioTheReaderIsAsked
    {
        [Fact]
        public async Task OncePerRenderNotAgainForThePrompt()
        {
            var flagOnce = 0;
            var rule = new ScriptedJudgingRule(
                "probe", "Probe", _ => flagOnce++ == 0 ? new RuleFlag("probe", "ask again", "evidence") : null);

            var (_, reader) = await RenderAsync(2008, 1971, [Line, Line + " Again."], rule);

            Assert.Equal(1, reader.Calls);
        }
    }
}
