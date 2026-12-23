// STORY-588 — One command runs mutation testing (SPEC F223.3–.5, F223.13, F223.19 · PLAN T843)
//
// BDD specification — xUnit. Drives tools/mutation/run.sh with a scripted `dotnet`; the real run is
// T843's own acceptance.

using System.Text.Json;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureOneCommandRunsMutationTesting
{
    const string TalkRules = "GenWave.TalkRules.Tests";
    const string TalkRulesRun = "GenWave.TalkRules";

    static string Filter(JsonElement config) => config.GetProperty("test-case-filter").GetString() ?? "";

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioOneSuite
    {
        readonly MutationHarness harness = new();

        public ScenarioOneSuite() => harness.Run("--suite", TalkRules);

        [Fact]
        public void StrykerRunsOnceForEachSource() =>
            Assert.Equal(MutationHarness.Pairs().Count(pair => pair.Suite == TalkRules), harness.Configs().Count);

        [Fact]
        public void EveryRunTurnsOffStoppingEarly() =>
            Assert.All(harness.StartedConfigs(), config => Assert.True(config.GetProperty("disable-bail").GetBoolean()));

        [Fact]
        public void EveryRunTurnsOffMixingMutants() =>
            Assert.All(harness.StartedConfigs(), config => Assert.True(config.GetProperty("disable-mix-mutants").GetBoolean()));

        [Fact]
        public void EveryRunLeavesOutIntegrationTests() =>
            Assert.All(harness.StartedConfigs(), config => Assert.Contains("Category!=Integration", Filter(config), StringComparison.Ordinal));

        [Fact]
        public void EveryRunLeavesOutScriptTests() =>
            Assert.All(harness.StartedConfigs(), config => Assert.Contains("Category!=Script", Filter(config), StringComparison.Ordinal));

        [Fact]
        public void EveryRunHasAWorkerCap() =>
            Assert.All(harness.StartedConfigs(), config => Assert.True(config.GetProperty("concurrency").GetInt32() > 0));

        [Fact]
        public void NothingIsWrittenInsideTheCheckout() =>
            Assert.DoesNotContain(harness.Paths().DefaultIfEmpty(harness.Checkout), path => path.StartsWith(harness.Checkout, StringComparison.Ordinal));

        /// <summary>Fails if the tests themselves already run at the lowest priority (nice 19): there is no lower one.</summary>
        [Fact]
        public void StrykerRunsAtLowerPriorityThanTheScript() =>
            Assert.True(harness.Niceness().Stryker > harness.Niceness().Script);

        [Fact]
        public void AResultFileIsWritten() =>
            Assert.NotEmpty(Directory.GetFiles(harness.OutDir, "result.json", SearchOption.AllDirectories));

        [Fact]
        public void TheSummaryNamesTheTestThatCaughtNothing() =>
            Assert.Contains("CatchesNothing", harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioEverything
    {
        readonly MutationHarness harness = new();

        public ScenarioEverything() => harness.Run("--all");

        [Fact]
        public void EveryPairInTheMapRuns() =>
            Assert.Equal(MutationHarness.Pairs().Sum(pair => pair.Slices), harness.Configs().Count);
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

        [Fact]
        public void NoFileIsInTwo() => Assert.Equal(files.Distinct(StringComparer.Ordinal).Count(), files.Count);

        [Fact]
        public void NoFileIsLeftOut() => Assert.Equal(sourceFiles, files.Count);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheResultOfOneRun
    {
        readonly JsonElement result;

        public ScenarioTheResultOfOneRun()
        {
            // Two caught (one by timing out) of three that count: the ignored one is left out.
            var harness = new MutationHarness
            {
                ReportPath = new MutationReport()
                    .Test("a", "Sample.FeatureSample+ScenarioOne.CatchesIt")
                    .Mutant("Killed", ["a"], "a")
                    .Mutant("Timeout", ["a"])
                    .Mutant("NoCoverage", [])
                    .Mutant("Ignored", [])
                    .Save(),
            };
            harness.Run("--suite", TalkRules);
            result = harness.Result(TalkRules, TalkRulesRun);
        }

        [Fact]
        public void NamesTheSuite() => Assert.Equal(TalkRules, result.GetProperty("suite").GetString());

        [Fact]
        public void NamesTheSource() => Assert.Equal("src/GenWave.TalkRules", result.GetProperty("source").GetString());

        [Fact]
        public void IsSliceOneWhenTheSourceIsNotSliced() => Assert.Equal(1, result.GetProperty("slice").GetInt32());

        [Fact]
        public void SaysItFinished() => Assert.True(result.GetProperty("finished").GetBoolean());

        [Fact]
        public void ScoresCaughtMutantsToOneDecimal() => Assert.Equal(66.7, result.GetProperty("score").GetDouble());

        [Fact]
        public void IsDated() => Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", result.GetProperty("date").GetString());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioCaughtAgainstOneSourceOnly
    {
        readonly MutationHarness harness = new();

        public ScenarioCaughtAgainstOneSourceOnly()
        {
            // Each test catches nothing against one source and something against the other.
            const string one = "Sample.FeatureSample+ScenarioOne.CatchesItInTalkRules";
            const string two = "Sample.FeatureSample+ScenarioTwo.CatchesItInCore";
            harness.Answering("GenWave.TalkRules.csproj", new MutationReport()
                .Test("a", one).Test("b", two)
                .Mutant("Killed", ["a"], "a").Mutant("Survived", ["b"]));
            harness.Answering("GenWave.Core.csproj", new MutationReport()
                .Of("src/GenWave.Core")
                .Test("a", one).Test("b", two)
                .Mutant("Survived", ["a"]).Mutant("Killed", ["b"], "b"));
            harness.Run("--suite", TalkRules);
        }

        [Fact]
        public void TheSummaryJoinsTheSources() => Assert.Contains("Caught nothing: 0", harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioASourceWithoutMutants
    {
        readonly MutationHarness harness = new()
        {
            ReportPath = new MutationReport()
                .Test("a", "Sample.FeatureSample+ScenarioOne.CatchesIt")
                .Mutant("CompileError", [])
                .Mutant("Ignored", [])
                .Save(),
        };
        readonly int exitCode;

        public ScenarioASourceWithoutMutants() => exitCode = harness.Run("--suite", TalkRules).ExitCode;

        [Fact]
        public void IsNotACrash() => Assert.Equal(0, exitCode);

        [Fact]
        public void HasNoScore() => Assert.Equal(JsonValueKind.Null, harness.Result(TalkRules, TalkRulesRun).GetProperty("score").ValueKind);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAnEmptySlice
    {
        const string Suite = "GenWave.Tiny.Tests";

        /// <summary>One source file split into three slices, so two of them are empty.</summary>
        readonly MutationHarness harness;

        public ScenarioAnEmptySlice()
        {
            harness = new MutationHarness();
            File.WriteAllText(Path.Combine(harness.Checkout, "tools", "mutation", "suites.json"),
                """{"suites":[{"tests":"GenWave.Tiny.Tests","sources":[{"project":"src/GenWave.Tiny","slices":3,"minutes":1}]}]}""");
            var source = Directory.CreateDirectory(Path.Combine(harness.Checkout, "src", "GenWave.Tiny")).FullName;
            File.WriteAllText(Path.Combine(source, "Only.cs"), "");
            harness.Run("--suite", Suite);
        }

        [Fact]
        public void StrykerRunsOnlyForTheSliceWithAFile() => Assert.Single(harness.Configs());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioManyCores
    {
        readonly MutationHarness harness = new() { Cores = 64 };

        public ScenarioManyCores() => harness.Run("--suite", TalkRules);

        [Fact]
        public void NoRunHasMoreThanEightWorkers() =>
            Assert.All(harness.StartedConfigs(), config => Assert.Equal(8, config.GetProperty("concurrency").GetInt32()));
    }

    /// <summary>A built DLL in the suite's <c>bin</c>, as Stryker would find it.</summary>
    static string BuiltDll(MutationHarness harness, string content)
    {
        var folder = Directory.CreateDirectory(Path.Combine(harness.Checkout, "tests", TalkRules, "bin", "Debug")).FullName;
        var dll = Path.Combine(folder, "Sample.dll");
        File.WriteAllText(dll, content);
        return dll;
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStrykerLeavesItsMutatedCopy
    {
        readonly MutationHarness harness = new() { Mutates = "bin/Debug/Sample.dll" };
        readonly string dll;

        public ScenarioStrykerLeavesItsMutatedCopy()
        {
            dll = BuiltDll(harness, "original");
            harness.Run("--suite", TalkRules);
        }

        [Fact]
        public void TheOriginalIsMovedBack() => Assert.Equal("original", File.ReadAllText(dll));

        [Fact]
        public void StrykerRan() => Assert.NotEmpty(harness.Configs());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAPartOfASuite
    {
        readonly MutationHarness harness = new();

        public ScenarioAPartOfASuite() => harness.Run("--suite", TalkRules, "--source", "src/GenWave.Core");

        [Fact]
        public void TheSummarySaysTheRestWasNotRun() =>
            Assert.Contains("Other sources or slices, if any, were not run", harness.Summary(), StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioAnUnknownSuite
    {
        readonly (int ExitCode, string StdOut, string StdErr) run = new MutationHarness().Run("--suite", "GenWave.Nope.Tests");

        [Fact]
        public void ExitsTwo() => Assert.Equal(2, run.ExitCode);

        [Fact]
        public void NamesTheSuitesItKnows() => Assert.Contains(TalkRules, run.StdErr, StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOutOfTime
    {
        readonly MutationHarness harness = new() { RunsOutOfTime = true };
        readonly int exitCode;

        public ScenarioOutOfTime() => exitCode = harness.Run("--suite", TalkRules).ExitCode;

        [Fact]
        public void ExitsZero() => Assert.Equal(0, exitCode);

        [Fact]
        public void TheSummarySaysSo() => Assert.Contains("did not finish", harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void TheResultSaysItDidNotFinish() => Assert.False(harness.Result(TalkRules, TalkRulesRun).GetProperty("finished").GetBoolean());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioABackupLeftByAnEarlierRun
    {
        readonly MutationHarness harness = new();
        readonly string dll;

        public ScenarioABackupLeftByAnEarlierRun()
        {
            dll = BuiltDll(harness, "current");
            File.WriteAllText($"{dll}.stryker-unchanged", "old");
            harness.Run("--suite", TalkRules);
        }

        [Fact]
        public void NeverReplacesTheCurrentDll() => Assert.Equal("current", File.ReadAllText(dll));

        [Fact]
        public void StrykerRan() => Assert.NotEmpty(harness.Configs());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStrykerCrashes
    {
        readonly (int ExitCode, string StdOut, string StdErr) run = new MutationHarness { StrykerExitCode = "1" }.Run("--suite", TalkRules);

        [Fact]
        public void SaysStrykerFailed() => Assert.Contains("Stryker failed", run.StdErr, StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void ExitsNonZero() => Assert.NotEqual(0, run.ExitCode);

        [Fact]
        public void ShowsTheEndOfStrykersLog() => Assert.Contains(MutationHarness.LastWords, run.StdErr, StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOnePairCrashes
    {
        readonly MutationHarness harness = new() { CrashesOn = "GenWave.TalkRules.csproj" };
        readonly int exitCode;

        public ScenarioOnePairCrashes() => exitCode = harness.Run("--suite", TalkRules).ExitCode;

        [Fact]
        public void TheOtherPairStillHasAResult() => Assert.True(harness.Result(TalkRules, "GenWave.Core").GetProperty("finished").GetBoolean());

        [Fact]
        public void TheSummaryNamesTheFailedPair() =>
            Assert.Contains("src/GenWave.TalkRules: Stryker failed", harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void ExitsOne() => Assert.Equal(1, exitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioBadArguments
    {
        static int ExitCodeOf(params string[] args) => new MutationHarness().Run(args).ExitCode;

        [Theory]
        [InlineData("first")]
        [InlineData("0")]
        [InlineData("8")]
        public void ABadSliceExitsTwo(string slice) => Assert.Equal(2, ExitCodeOf("--suite", "GenWave.Host.Tests", "--slice", slice));

        [Fact]
        public void AnUnknownSourceExitsTwo() => Assert.Equal(2, ExitCodeOf("--suite", TalkRules, "--source", "src/GenWave.Nope"));

        [Fact]
        public void AnUnknownFlagExitsTwo() => Assert.Equal(2, ExitCodeOf("--all", "--fast"));

        [Fact]
        public void AMissingValueIsNamed() =>
            Assert.Contains("Missing value for --suite", new MutationHarness().Run("--suite").StdErr, StringComparison.Ordinal);

        [Fact]
        public void AnOutputFolderInsideTheCheckoutExitsTwo()
        {
            var harness = new MutationHarness();
            harness.OutDir = Path.Combine(harness.Checkout, "TestResults", "mutation-refused");

            Assert.Equal(2, harness.Run("--suite", TalkRules).ExitCode);
        }
    }
}
