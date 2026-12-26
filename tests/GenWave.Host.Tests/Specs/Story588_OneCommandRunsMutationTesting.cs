// STORY-588 — One command runs mutation testing (SPEC F223.3–.5, F223.13, F223.16, F223.16a, F223.19 · PLAN T843, T843c, T847a)
//
// BDD specification — xUnit. Drives tools/mutation/run.sh with a scripted `dotnet`; the real run is
// T843's and T843c's own acceptance.

using System.Text.Json;
using System.Text.RegularExpressions;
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

    /// <summary>One suite with two sources: one pair lists kinds of change to leave out, the other doesn't.</summary>
    [Trait("Category", "Script")]
    public sealed class ScenarioKindsOfChangeLeftOut(ScenarioKindsOfChangeLeftOut.Run run) : IClassFixture<ScenarioKindsOfChangeLeftOut.Run>
    {
        public sealed class Run
        {
            internal MutationHarness Harness { get; } = new();

            public Run()
            {
                Harness.Write("tools/mutation/suites.json",
                    """{"suites":[{"tests":"GenWave.Tiny.Tests","sources":[{"project":"src/GenWave.TalkRules","slices":1,"minutes":1,"ignore":["string","linq"]},{"project":"src/GenWave.Core","slices":1,"minutes":1}]}]}""");
                Harness.Run("--suite", TinySuite);
            }
        }

        JsonElement ConfigOf(string project) =>
            run.Harness.StartedConfigs().Single(config => config.GetProperty("project").GetString() == project);

        [Fact]
        public void ThePairsListIsPassedToStryker() => Assert.Equal(
            ["string", "linq"],
            ConfigOf("GenWave.TalkRules.csproj").GetProperty("ignore-mutations").EnumerateArray().Select(kind => kind.GetString()));

        [Fact]
        public void APairWithoutAListSendsNone() =>
            Assert.False(ConfigOf("GenWave.Core.csproj").TryGetProperty("ignore-mutations", out _));
    }

    /// <summary>A run cut off by Stryker's time limit credits only the tests that had already failed.</summary>
    [Trait("Category", "Script")]
    public sealed class ScenarioExtraTimeForSlowTests(ScenarioExtraTimeForSlowTests.Run run) : IClassFixture<ScenarioExtraTimeForSlowTests.Run>
    {
        public sealed class Run
        {
            internal MutationHarness Harness { get; } = new();

            public Run()
            {
                Harness.Write("tools/mutation/suites.json",
                    """{"suites":[{"tests":"GenWave.Tiny.Tests","sources":[{"project":"src/GenWave.TalkRules","slices":1,"minutes":1,"extraSeconds":60},{"project":"src/GenWave.Core","slices":1,"minutes":1}]}]}""");
                Harness.Run("--suite", TinySuite);
            }
        }

        JsonElement ConfigOf(string project) =>
            run.Harness.StartedConfigs().Single(config => config.GetProperty("project").GetString() == project);

        [Fact]
        public void ThePairsSecondsArePassedToStrykerAsMilliseconds() =>
            Assert.Equal(60_000, ConfigOf("GenWave.TalkRules.csproj").GetProperty("additional-timeout").GetInt32());

        [Fact]
        public void APairWithoutThemKeepsStrykersOwnLimit() =>
            Assert.False(ConfigOf("GenWave.Core.csproj").TryGetProperty("additional-timeout", out _));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioEverything
    {
        readonly MutationHarness harness = new();

        /// <summary>A split suite without test files has no slice to run, so those get their real ones.</summary>
        public ScenarioEverything()
        {
            foreach (var pair in MutationHarness.Pairs().Where(pair => pair.Slices > 1))
                harness.CopyTestsOf(pair.Suite);
            harness.Run("--all");
        }

        [Fact]
        public void EveryPairInTheMapRuns() =>
            Assert.Equal(MutationHarness.Pairs().Sum(pair => pair.Slices), harness.Configs().Count);
    }

    /// <summary>Every slice of a real split suite, in one <c>run.sh</c> call.</summary>
    [Trait("Category", "Script")]
    public abstract class AllSlices
    {
        internal MutationHarness Harness { get; }
        internal int Slices { get; }

        /// <summary>The <c>FullyQualifiedName~</c> values of every run's filter, each once per run.</summary>
        internal IReadOnlyList<string> Terms { get; }

        /// <summary>
        /// Read from the test files here, not by the script: both terms of every top-level class of a file
        /// with tests and no Script trait. A file that mixes the two is left to the made-up suite below.
        /// </summary>
        internal IReadOnlyList<string> ExpectedTerms { get; }

        private protected AllSlices(string suite)
        {
            Harness = new MutationHarness().CopyTestsOf(suite);
            Slices = MutationHarness.Pairs().Single(pair => pair.Suite == suite).Slices;
            Harness.Run("--suite", suite);
            Terms = Harness.StartedConfigs()
                .SelectMany(config => Regex.Matches(Filter(config), @"FullyQualifiedName~([^|)]+)").Select(match => match.Groups[1].Value))
                .ToList();
            ExpectedTerms = MutationHarness.TestFilesOf(suite)
                .Select(path => File.ReadAllText(Path.Combine(MutationHarness.Repo, path)))
                .Where(text => Regex.IsMatch(text, @"^\s*\[(Fact|Theory)\b", RegexOptions.Multiline)
                    && !Regex.IsMatch(text, @"^\s*\[Trait\(""Category"", ""Script""\)\]", RegexOptions.Multiline))
                .SelectMany(text =>
                {
                    var space = Regex.Match(text, @"^namespace\s+([\w.]+)\s*;", RegexOptions.Multiline).Groups[1].Value;
                    return Regex.Matches(text, @"^(?:(?:public|internal|static|sealed|abstract|partial)\s+)*class\s+(\w+)", RegexOptions.Multiline)
                        .Select(match => $"{space}.{match.Groups[1].Value}");
                })
                .SelectMany(name => (string[])[$"{name}+", $"{name}."])
                .ToList();
        }
    }

    [Trait("Category", "Script")]
    public abstract class SplitSuiteFacts(AllSlices run)
    {
        [Fact]
        public void EverySliceHasARun() => Assert.Equal(run.Slices, run.Harness.Configs().Count);

        [Fact]
        public void NoClassIsInTwoSlices() => Assert.Equal(run.Terms.Distinct(StringComparer.Ordinal).Count(), run.Terms.Count);

        [Fact]
        public void NoClassIsLeftOut() => Assert.Empty(run.ExpectedTerms.Except(run.Terms, StringComparer.Ordinal));

        [Fact]
        public void TheFilterNamesWholeClasses() => Assert.All(run.Terms, term => Assert.Matches(@"^[\w.]+[+.]$", term));

        [Fact]
        public void EveryRunMutatesTheWholeSource() =>
            Assert.All(run.Harness.StartedConfigs(), config => Assert.False(config.TryGetProperty("mutate", out _)));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAllSlicesOfHost(ScenarioAllSlicesOfHost.Run run) : SplitSuiteFacts(run), IClassFixture<ScenarioAllSlicesOfHost.Run>
    {
        public sealed class Run() : AllSlices("GenWave.Host.Tests");
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAllSlicesOfVoiceOff(ScenarioAllSlicesOfVoiceOff.Run run) : SplitSuiteFacts(run), IClassFixture<ScenarioAllSlicesOfVoiceOff.Run>
    {
        public sealed class Run() : AllSlices("GenWave.VoiceOff.Tests");
    }

    const string TinySuite = "GenWave.Tiny.Tests";

    /// <summary>Not written out in the samples: the script-trait guard would read them as classes of this file.</summary>
    const string FactLine = "[Fact]";
    const string ScriptLine = "[Trait(\"Category\", \"Script\")]";

    static string TinyFile(string name) => $"tests/{TinySuite}/{name}.cs";

    /// <summary>A test file with one class per scenario, laid out as the specs of this repository are.</summary>
    static string TinyTests(string className, string scenarioAttribute = "") => $$"""
        namespace Sample.Specs;

        public static class {{className}}
        {
            {{scenarioAttribute}}
            public sealed class ScenarioOne
            {
                {{FactLine}}
                public void Method() { }
            }
        }
        """;

    /// <summary>A Script class in the given form, followed by a class with a plain test.</summary>
    static string TinyScriptClassThenTests(string className, string scriptClass) => $$"""
        namespace Sample.Specs;

        public static class {{className}}
        {
            {{ScriptLine}}
            {{scriptClass}}

            public sealed class ScenarioPlain
            {
                {{FactLine}}
                public void Method() { }
            }
        }
        """;

    /// <summary>Which slice ran each class of the made-up suite.</summary>
    static Dictionary<string, int> SliceOfEachClass(MutationHarness harness) =>
        harness.StartedConfigs().Zip(harness.SlicesRun())
            .SelectMany(run => Regex.Matches(Filter(run.First), @"Sample\.Specs\.(\w+)\+").Select(match => (Class: match.Groups[1].Value, Slice: run.Second)))
            .ToDictionary(found => found.Class, found => found.Slice, StringComparer.Ordinal);

    [Trait("Category", "Script")]
    public sealed class ScenarioAnEmptySlice
    {
        readonly MutationHarness harness;

        /// <summary>One test file split into three slices, so two of them are empty.</summary>
        public ScenarioAnEmptySlice()
        {
            harness = new MutationHarness().SplitTinySuite(3).Write(TinyFile("Only"), TinyTests("FeatureOnly"));
            harness.Run("--suite", TinySuite);
        }

        [Fact]
        public void StrykerRunsOnlyForTheSliceWithATestClass() => Assert.Single(harness.Configs());

        [Fact]
        public void TheOtherSlicesHadNothingToCheck() => Assert.Equal(2, Regex.Count(harness.Summary(), "nothing to check"));

        [Fact]
        public void TheSliceThatRanIsOnlyCalledFinished() => Assert.Contains(": finished", harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void NoSliceHasAScore() => Assert.All(
            Enumerable.Range(1, 3),
            slice => Assert.Equal(JsonValueKind.Null, harness.Result(TinySuite, $"GenWave.TalkRules-{slice}").GetProperty("score").ValueKind));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioASliceWithNoTestToRun
    {
        readonly MutationHarness harness = new() { NoTestMatches = true };

        public ScenarioASliceWithNoTestToRun() =>
            harness.SplitTinySuite(2).Write(TinyFile("Only"), TinyTests("FeatureOnly")).Run("--suite", TinySuite);

        [Fact]
        public void HadNothingToCheck() => Assert.Contains("nothing to check (no test to run)", harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioATestFileIsAdded
    {
        readonly Dictionary<string, int> before;
        readonly Dictionary<string, int> after;

        public ScenarioATestFileIsAdded()
        {
            before = SliceOfEachClass(Run(new MutationHarness()));
            after = SliceOfEachClass(Run(new MutationHarness().Write(TinyFile("Added"), TinyTests("FeatureAdded"))));
        }

        static MutationHarness Run(MutationHarness harness)
        {
            harness.SplitTinySuite(3);
            foreach (var name in (string[])["One", "Two", "Three", "Four"])
                harness.Write(TinyFile(name), TinyTests($"Feature{name}"));
            harness.Run("--suite", TinySuite);
            return harness;
        }

        [Fact]
        public void NoOtherFileMoves() => Assert.Equal(before, after.Where(entry => entry.Key != "FeatureAdded").ToDictionary());

        [Fact]
        public void TheNewFileIsInASlice() => Assert.Contains("FeatureAdded", after.Keys);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTestFilesWithScriptTests
    {
        readonly MutationHarness harness;

        public ScenarioTestFilesWithScriptTests()
        {
            harness = new MutationHarness().SplitTinySuite(1)
                .Write(TinyFile("Scripts"), TinyTests("FeatureScripts", ScriptLine))
                .Write(TinyFile("Mixed"), TinyTests("FeatureScripted", ScriptLine) + "\n\n" + $$"""
                    public static class FeaturePlain
                    {
                        public sealed class ScenarioOne
                        {
                            {{FactLine}}
                            public void Method() { }
                        }
                    }
                    """)
                .Write(TinyFile("Unread"), $"class Loose\n{{\n    {FactLine}\n    void Method() {{ }}\n}}\n")
                .Write(TinyFile("NoBody"), TinyScriptClassThenTests("FeatureNoBody", "public sealed class ScenarioScript() : Facts(\"x\");"))
                .Write(TinyFile("EmptyBody"), TinyScriptClassThenTests("FeatureEmptyBody", "public sealed class ScenarioScript : Facts\n    { }"))
                .Write(TinyFile("Inherits"), "namespace Sample.Specs;\n\npublic sealed class FeatureInherits : Facts;\n")
                .Write(TinyFile("InheritsBelow"), "namespace Sample.Specs;\n\npublic sealed class FeatureInheritsBelow()\n    : Facts(\"x\");\n")
                .Write(TinyFile("Qualified"), """
                    namespace Sample.Specs;

                    public static class FeatureQualified
                    {
                        [Xunit.Fact]
                        public static void Method() { }
                    }
                    """);
            // One slice in the map is an unsliced suite, so ask for two and let both run.
            harness.SplitTinySuite(2).Run("--suite", TinySuite);
        }

        string Filters() => string.Concat(harness.StartedConfigs().Select(Filter));

        [Fact]
        public void AFileThatAlsoHoldsOtherTestsIsKept() => Assert.Contains("Sample.Specs.FeaturePlain+", Filters(), StringComparison.Ordinal);

        [Fact]
        public void AFileOfScriptTestsIsLeftOut() => Assert.DoesNotContain("FeatureScripts", Filters(), StringComparison.Ordinal);

        [Fact]
        public void TheSummaryCountsTheFileWithoutAReadableClass() =>
            Assert.Matches(@"no readable namespace and class[^\n]*\b1\.", harness.Summary());

        [Fact]
        public void TestsAfterAScriptClassWithoutABodyAreKept() => Assert.Contains("Sample.Specs.FeatureNoBody+", Filters(), StringComparison.Ordinal);

        [Fact]
        public void TestsAfterAScriptClassClosedOnItsOwnLineAreKept() =>
            Assert.Contains("Sample.Specs.FeatureEmptyBody+", Filters(), StringComparison.Ordinal);

        [Fact]
        public void AClassThatOnlyInheritsItsTestsIsKept() => Assert.Contains("Sample.Specs.FeatureInherits.", Filters(), StringComparison.Ordinal);

        [Fact]
        public void ABaseClassOnTheNextLineCounts() => Assert.Contains("Sample.Specs.FeatureInheritsBelow.", Filters(), StringComparison.Ordinal);

        [Fact]
        public void AFactNamedInFullIsSeen() => Assert.Contains("Sample.Specs.FeatureQualified.", Filters(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioASuiteSplitForOneSourceOnly
    {
        readonly MutationHarness harness = new();

        public ScenarioASuiteSplitForOneSourceOnly()
        {
            harness.Write("tools/mutation/suites.json",
                """{"suites":[{"tests":"GenWave.Tiny.Tests","sources":[{"project":"src/GenWave.TalkRules","slices":2,"minutes":1},{"project":"src/GenWave.Core","slices":1,"minutes":1}]}]}""");
            // "Five" falls in the last slice, so its class is the one that would be left over.
            foreach (var name in (string[])["One", "Five"])
                harness.Write(TinyFile(name), TinyTests($"Feature{name}"));
            harness.Run("--suite", TinySuite);
        }

        [Fact]
        public void TheUnslicedSourceRunsEveryTest() => Assert.DoesNotContain(
            "FullyQualifiedName",
            Filter(harness.StartedConfigs().Single(config => config.GetProperty("project").GetString() == "GenWave.Core.csproj")),
            StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOneSlice
    {
        readonly MutationHarness harness = new();

        public ScenarioOneSlice() =>
            harness.SplitTinySuite(2).Write(TinyFile("Only"), TinyTests("FeatureOnly")).Run("--suite", TinySuite, "--slice", "1");

        [Fact]
        public void TheSummarySaysTheOtherSlicesWereNotRun() =>
            Assert.Contains("The tests of other slices were not run", harness.Summary(), StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------
    // A THROWAWAY HOME
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioAThrowawayHome
    {
        readonly MutationHarness harness = new();
        readonly int exitCode;

        public ScenarioAThrowawayHome() => exitCode = harness.Run("--suite", TalkRules).ExitCode;

        [Fact]
        public void IsNotTheCallersHome() => Assert.DoesNotContain(harness.CallersHome, harness.Homes().Select(run => run.Home));

        [Fact]
        public void IsEmpty() => Assert.All(harness.Homes(), run => Assert.Equal(0, run.Entries));

        [Fact]
        public void IsNewForEachRun() => Assert.Equal(harness.Configs().Count, harness.Homes().Select(run => run.Home).Distinct().Count());

        [Fact]
        public void IsGoneBeforeTheNextRun() => Assert.All(harness.Homes(), run => Assert.Equal(0, run.EarlierHomesLeft));

        [Fact]
        public void IsGoneAfterwardsThoughAFolderWasClosed() => Assert.All(harness.Homes(), run => Assert.False(Directory.Exists(run.Home)));

        [Fact]
        public void RemovingItDoesNotFailTheRun() => Assert.Equal(0, exitCode);

        [Fact]
        public void HidesTheCallersXdgFolders() => Assert.All(harness.Homes(), run => Assert.Empty(run.XdgFolders));

        [Fact]
        public void LeavesTheNuGetPackagesWhereTheyAre() => Assert.All(
            harness.Homes(), run => Assert.Equal(Path.Combine(harness.CallersHome, ".nuget", "packages"), run.NuGetPackages));

        [Fact]
        public void KeepsTheDotnetSettingsOutOfTheCallersHome() => Assert.All(
            harness.Homes(), run => Assert.DoesNotContain(harness.CallersHome, run.DotnetCliHome, StringComparison.Ordinal));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheHomeOfACrashedRun
    {
        readonly MutationHarness harness = new() { StrykerExitCode = "1" };

        public ScenarioTheHomeOfACrashedRun() => harness.Run("--suite", TalkRules);

        [Fact]
        public void IsGone() => Assert.All(harness.Homes(), run => Assert.False(Directory.Exists(run.Home)));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheHomeOfARunOutOfTime
    {
        readonly MutationHarness harness = new() { RunsOutOfTime = true };

        public ScenarioTheHomeOfARunOutOfTime() => harness.Run("--suite", TalkRules);

        [Fact]
        public void IsGoneBeforeTheNextRun() => Assert.All(harness.Homes(), run => Assert.Equal(0, run.EarlierHomesLeft));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioNoHomeCanBeMade
    {
        readonly MutationHarness harness = new() { NoHomeCanBeMade = true };
        readonly (int ExitCode, string StdOut, string StdErr) run;

        public ScenarioNoHomeCanBeMade() => run = harness.Run("--suite", TalkRules);

        [Fact]
        public void StrykerNeverStarts() => Assert.Empty(harness.Configs());

        [Fact]
        public void ExitsOne() => Assert.Equal(1, run.ExitCode);

        [Fact]
        public void SaysWhy() => Assert.Contains("Could not make a home folder", run.StdErr, StringComparison.Ordinal);

        [Fact]
        public void TheSummaryNamesTheFailedRun() =>
            Assert.Contains("src/GenWave.TalkRules: Stryker failed", harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStoppedAgainWhileCleaningUp
    {
        readonly MutationHarness harness = new() { StoppedWhileCleaningUp = true };

        public ScenarioStoppedAgainWhileCleaningUp() => harness.Run("--suite", TalkRules);

        [Fact]
        public void TheWorkFolderIsStillRemoved() => Assert.False(Directory.Exists(
            Path.GetDirectoryName(harness.Paths().First(path => Path.GetFileName(path) == "config.json"))));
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
    public sealed class ScenarioTheHomeOfAStoppedRun
    {
        readonly MutationHarness harness = new() { StoppedWhileRunning = true };
        readonly int exitCode;

        public ScenarioTheHomeOfAStoppedRun() => exitCode = harness.Run("--suite", TalkRules).ExitCode;

        [Fact]
        public void TheScriptStops() => Assert.Equal(130, exitCode);

        [Fact]
        public void IsGone() => Assert.All(harness.Homes(), run => Assert.False(Directory.Exists(run.Home)));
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
            Assert.Contains("Other sources, if any, were not run", harness.Summary(), StringComparison.Ordinal);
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

    // ---------------------------------------------------------------------
    // ONE TIME LIMIT FOR THE WHOLE CALL (--minutes). A run of TalkRules has two pairs of 30 minutes.
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioMinutesShorterThanThePairsOwn
    {
        readonly MutationHarness harness = new() { SetupTakesSeconds = 100, RunTakesSeconds = 200 };

        public ScenarioMinutesShorterThanThePairsOwn() => harness.Run("--suite", TalkRules, "--minutes", "10");

        /// <summary>600 seconds, less the 100 before the first run and then the 200 it took.</summary>
        [Fact]
        public void EachRunGetsWhatIsLeft() => Assert.Equal([500, 300], harness.Limits());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioMinutesLongerThanThePairsOwn
    {
        readonly MutationHarness harness = new() { RunTakesSeconds = 200 };

        public ScenarioMinutesLongerThanThePairsOwn() => harness.Run("--suite", TalkRules, "--minutes", "100");

        [Fact]
        public void EachRunKeepsItsPairsLimit() => Assert.Equal([1800, 1800], harness.Limits());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioNoMinutes
    {
        readonly MutationHarness harness = new() { SetupTakesSeconds = 5000, RunTakesSeconds = 5000 };

        public ScenarioNoMinutes() => harness.Run("--suite", TalkRules);

        [Fact]
        public void EachRunKeepsItsPairsLimit() => Assert.Equal([1800, 1800], harness.Limits());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioMinutesSpentBeforeTheSecondPair(ScenarioMinutesSpentBeforeTheSecondPair.Run run) : IClassFixture<ScenarioMinutesSpentBeforeTheSecondPair.Run>
    {
        public sealed class Run
        {
            // Longer than the whole limit, so the time left would be below zero.
            internal MutationHarness Harness { get; } = new() { RunTakesSeconds = 90 };
            internal int ExitCode { get; }

            public Run() => ExitCode = Harness.Run("--suite", TalkRules, "--minutes", "1").ExitCode;
        }

        [Fact]
        public void TheSecondPairIsNotStarted() => Assert.Single(run.Harness.Configs());

        [Fact]
        public void ExitsZero() => Assert.Equal(0, run.ExitCode);

        [Fact]
        public void TheSummaryNamesIt() =>
            Assert.Contains("src/GenWave.Core: did not finish", run.Harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void ItsResultSaysItDidNotFinish() =>
            Assert.False(run.Harness.Result(TalkRules, "GenWave.Core").GetProperty("finished").GetBoolean());

        [Fact]
        public void TheSummaryWarnsThatRunsAreMissing() =>
            Assert.Contains("Some runs gave no report", run.Harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioMinutesSpentWithEmptySlices
    {
        readonly MutationHarness harness = new() { SetupTakesSeconds = 60 };

        public ScenarioMinutesSpentWithEmptySlices() =>
            harness.SplitTinySuite(3).Write(TinyFile("Only"), TinyTests("FeatureOnly")).Run("--suite", TinySuite, "--minutes", "1");

        [Fact]
        public void TheEmptySlicesStillHadNothingToCheck() => Assert.Equal(2, Regex.Count(harness.Summary(), "nothing to check"));

        [Fact]
        public void TheOtherSliceDidNotFinish() => Assert.Equal(1, Regex.Count(harness.Summary(), ": did not finish"));
    }

    /// <summary>The first run leaves 20 of the 60 seconds to list the suite; the second leaves none.</summary>
    [Trait("Category", "Script")]
    public sealed class ScenarioMinutesAndASuiteToList(ScenarioMinutesAndASuiteToList.Run run) : IClassFixture<ScenarioMinutesAndASuiteToList.Run>
    {
        public sealed class Run
        {
            internal MutationHarness Harness { get; } = new()
            {
                ChangedFiles = "tests/GenWave.TalkRules.Tests/Specs/Story569_ChatAndAdRulesMoved.cs\n",
                NoTestMatches = true,
                RunTakesSeconds = 40,
            };
            internal int ExitCode { get; }

            public Run() => ExitCode = Harness.Run("--changed", "--minutes", "1").ExitCode;
        }

        [Fact]
        public void TheListingGetsWhatIsLeft() => Assert.Equal([20], run.Harness.ListingLimits());

        [Fact]
        public void APairWithNoTimeToListDidNotFinish() =>
            Assert.Contains("src/GenWave.Core: did not finish", run.Harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void ExitsZero() => Assert.Equal(0, run.ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAListingCutShortByMinutes
    {
        readonly MutationHarness harness = new() { SetupTakesSeconds = 1, NoTestMatches = true, ListingTimesOut = true };
        readonly int exitCode;

        public ScenarioAListingCutShortByMinutes() =>
            exitCode = harness.SplitTinySuite(2).Write(TinyFile("Only"), TinyTests("FeatureOnly"))
                .Run("--suite", TinySuite, "--minutes", "1").ExitCode;

        /// <summary>The pair's own limit is one minute too; the second spent before the run makes --minutes the shorter.</summary>
        [Fact]
        public void IsNotAFailure() => Assert.Equal(0, exitCode);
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
        public void ABadSliceExitsTwo(string slice) => Assert.Equal(2, ExitCodeOf("--suite", "GenWave.Host.Tests", "--slice", slice));

        [Fact]
        public void ASliceBeyondTheMapExitsTwo()
        {
            var slices = MutationHarness.Pairs().Single(pair => pair.Suite == "GenWave.Host.Tests").Slices;

            Assert.Equal(2, ExitCodeOf("--suite", "GenWave.Host.Tests", "--slice", $"{slices + 1}"));
        }

        [Fact]
        public void AnUnknownSourceExitsTwo() => Assert.Equal(2, ExitCodeOf("--suite", TalkRules, "--source", "src/GenWave.Nope"));

        [Theory]
        [InlineData("0")]
        [InlineData("05")]
        [InlineData("-1")]
        [InlineData("1.5")]
        [InlineData("soon")]
        [InlineData("10000")]
        [InlineData("")]
        public void ABadNumberOfMinutesExitsTwo(string minutes) => Assert.Equal(2, ExitCodeOf("--suite", TalkRules, "--minutes", minutes));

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
