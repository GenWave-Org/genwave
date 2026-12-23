// STORY-588 — One command runs mutation testing (SPEC F223.3–.5, F223.13, F223.19 · PLAN T843)
//
// BDD specification — xUnit. Drives tools/mutation/run.sh with a scripted `dotnet`; the real run is
// T843's own acceptance.

using System.Text.Json;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureOneCommandRunsMutationTesting
{
    const string Pending = "pending: T843";
    const string TalkRules = "GenWave.TalkRules.Tests";

    static string Filter(JsonElement config) => config.GetProperty("test-case-filter").GetString() ?? "";

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioOneSuite
    {
        readonly MutationHarness harness = new();

        public ScenarioOneSuite() => harness.Run("--suite", TalkRules);

        [Fact(Skip = Pending)]
        public void StrykerRunsOnceForEachSource() =>
            Assert.Equal(MutationHarness.Pairs().Count(pair => pair.Suite == TalkRules), harness.Configs().Count);

        [Fact(Skip = Pending)]
        public void EveryRunTurnsOffStoppingEarly() =>
            Assert.All(harness.StartedConfigs(), config => Assert.True(config.GetProperty("disable-bail").GetBoolean()));

        [Fact(Skip = Pending)]
        public void EveryRunLeavesOutIntegrationTests() =>
            Assert.All(harness.StartedConfigs(), config => Assert.Contains("Category!=Integration", Filter(config), StringComparison.Ordinal));

        [Fact(Skip = Pending)]
        public void EveryRunLeavesOutScriptTests() =>
            Assert.All(harness.StartedConfigs(), config => Assert.Contains("Category!=Script", Filter(config), StringComparison.Ordinal));

        [Fact(Skip = Pending)]
        public void EveryRunHasAWorkerCap() =>
            Assert.All(harness.StartedConfigs(), config => Assert.True(config.GetProperty("concurrency").GetInt32() > 0));

        [Fact(Skip = Pending)]
        public void NothingIsWrittenInsideTheCheckout() =>
            Assert.DoesNotContain(harness.Paths().DefaultIfEmpty(MutationHarness.Repo), path => path.StartsWith(MutationHarness.Repo, StringComparison.Ordinal));

        [Fact(Skip = Pending)]
        public void AResultFileIsWritten() =>
            Assert.NotEmpty(Directory.GetFiles(harness.OutDir, "result.json", SearchOption.AllDirectories));

        [Fact(Skip = Pending)]
        public void TheSummaryNamesTheTestThatCaughtNothing() =>
            Assert.Contains("CatchesNothing", harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioEverything
    {
        readonly MutationHarness harness = new();

        public ScenarioEverything() => harness.Run("--all");

        [Fact(Skip = Pending)]
        public void EveryPairInTheMapRuns() =>
            Assert.True(harness.Configs().Count >= MutationHarness.Pairs().Count);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAllSlicesOfHost
    {
        readonly List<string> files = [];
        readonly int sourceFiles;

        public ScenarioAllSlicesOfHost()
        {
            const string source = "src/GenWave.Host";
            var slices = MutationHarness.Pairs().Single(pair => pair.Source == source && pair.Suite == "GenWave.Host.Tests").Slices;
            for (var slice = 1; slice <= slices; slice++)
            {
                var harness = new MutationHarness();
                harness.Run("--suite", "GenWave.Host.Tests", "--source", source, "--slice", $"{slice}");
                files.AddRange(harness.Configs().SelectMany(config => config.GetProperty("mutate").EnumerateArray()).Select(entry => entry.GetString() ?? ""));
            }

            var folder = Path.Combine(MutationHarness.Repo, source);
            sourceFiles = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(folder, path))
                .Count(path => !path.StartsWith("bin/", StringComparison.Ordinal) && !path.StartsWith("obj/", StringComparison.Ordinal));
        }

        [Fact(Skip = Pending)]
        public void NoFileIsInTwo() => Assert.Equal(files.Distinct(StringComparer.Ordinal).Count(), files.Count);

        [Fact(Skip = Pending)]
        public void NoFileIsLeftOut() => Assert.Equal(sourceFiles, files.Count);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioAnUnknownSuite
    {
        readonly (int ExitCode, string StdOut, string StdErr) run = new MutationHarness().Run("--suite", "GenWave.Nope.Tests");

        [Fact(Skip = Pending)]
        public void ExitsTwo() => Assert.Equal(2, run.ExitCode);

        [Fact(Skip = Pending)]
        public void NamesTheSuitesItKnows() => Assert.Contains(TalkRules, run.StdErr, StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOutOfTime
    {
        readonly MutationHarness harness = new() { RunsOutOfTime = true };
        readonly int exitCode;

        public ScenarioOutOfTime() => exitCode = harness.Run("--suite", TalkRules).ExitCode;

        [Fact(Skip = Pending)]
        public void ExitsZero() => Assert.Equal(0, exitCode);

        [Fact(Skip = Pending)]
        public void TheSummarySaysSo() => Assert.Contains("did not finish", harness.Summary(), StringComparison.OrdinalIgnoreCase);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStrykerCrashes
    {
        readonly (int ExitCode, string StdOut, string StdErr) run = new MutationHarness { StrykerExitCode = "1" }.Run("--suite", TalkRules);

        [Fact(Skip = Pending)]
        public void SaysStrykerFailed() => Assert.Contains("Stryker failed", run.StdErr, StringComparison.OrdinalIgnoreCase);

        [Fact(Skip = Pending)]
        public void ExitsNonZero() => Assert.NotEqual(0, run.ExitCode);
    }
}
