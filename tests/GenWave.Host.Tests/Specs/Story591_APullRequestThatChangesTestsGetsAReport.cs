// STORY-591 — A PR that changes tests gets a report (SPEC F223.10–.14, F223.16a · PLAN T845/T848, T847a)
//
// BDD specification — xUnit. AC1, AC2 and the sad paths drive `run.sh --changed` over a real scratch
// git repository with a scripted `dotnet`; AC3–AC5 are text pins over .github/workflows/mutation.yml.
// The scripts of the steps that start a run by hand and show the summary are also run. The real PR (AC6)
// is T849. A scenario's run is shared by its facts (IClassFixture).

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureAPullRequestThatChangesTestsGetsAReport
{
    static string WorkflowFile(string name) => File.ReadAllText(Path.Combine(MutationHarness.Repo, ".github", "workflows", name));

    /// <summary>mutation.yml without its comments and blank lines, so a check can't match a line that is switched off.</summary>
    static string Workflow => Regex.Replace(
        Regex.Replace(WorkflowFile("mutation.yml"), @"(?m)^[ \t]*(#.*)?\n", ""), @"(?m)[ \t]+#.*$", "");

    static string Job(string name)
    {
        var match = Regex.Match(Workflow, $@"^  {Regex.Escape(name)}:\n(.*?)(?=^  [a-z-]+:\n|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value : throw new InvalidOperationException($"mutation.yml has no job named {name}");
    }

    /// <summary>The script of a step's <c>run: |</c> block.</summary>
    static string Script(string job, string step)
    {
        var lines = Regex.Match(Job(job), $@"- name: {step}\n(?:        .*\n)*?        run: \|\n((?:          .*\n)+)").Groups[1].Value;
        return lines.Length > 0 ? lines : throw new InvalidOperationException($"the job {job} has no script named {step}");
    }

    /// <summary>Every <c>run:</c> of the workflow, with the lines indented below it.</summary>
    static IReadOnlyList<string> RunBlocks() =>
        Regex.Matches(Workflow, @"(?m)^(?<indent>[ ]*)(?<dash>- )?run:.*\n(?:\k<indent>(?(dash)  ) .*\n)*")
            .Select(match => match.Value).ToList();

    static string Filter(MutationHarness harness) => harness.StartedConfigs()[0].GetProperty("test-case-filter").GetString() ?? "";

    /// <summary>The <c>FullyQualifiedName~</c> values of the first run's filter: a test runs when its name holds one.</summary>
    static IReadOnlyList<string> ClassTerms(MutationHarness harness) =>
        Regex.Matches(Filter(harness), @"FullyQualifiedName~([^|)]+)").Select(match => match.Groups[1].Value).ToList();

    /// <summary>Not written out in the sample: the script-trait guard would read the sample as a test class of this file.</summary>
    const string FactAttributeLine = "[Fact]";

    /// <summary>A test file with one class, laid out as the specs of this repository are.</summary>
    static string TestFile(string className) => $$"""
        namespace Sample.Specs;

        public static class {{className}}
        {
            public sealed class ScenarioOne
            {
                {{FactAttributeLine}}
                public void Method() { }
            }
        }
        """;

    /// <summary>One <c>run.sh</c> call, and the repository it ran in, shared by the facts of a scenario.</summary>
    public abstract class SharedRun
    {
        internal MutationHarness Harness { get; }
        internal (int ExitCode, string StdOut, string StdErr) Result { get; }

        private protected SharedRun(MutationHarness harness, params string[] args)
        {
            Harness = harness;
            Result = harness.Run(args);
        }
    }

    const string TalkRulesSpec = "tests/GenWave.TalkRules.Tests/Specs/Sample.cs";
    static string Target(MutationHarness harness) => harness.StartedConfigs()[0].GetProperty("since").GetProperty("target").GetString() ?? "";

    const string TalkRulesChange = "tests/GenWave.TalkRules.Tests/Specs/Story569_ChatAndAdRulesMoved.cs\n";
    const string MutatedFile = "src/GenWave.TalkRules/Sample.cs";

    // ---------------------------------------------------------------------
    // HAPPY PATH — the runner
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioOneTalkRulesSpecFileChanged(ScenarioOneTalkRulesSpecFileChanged.Run run) : IClassFixture<ScenarioOneTalkRulesSpecFileChanged.Run>
    {
        public sealed class Run : SharedRun
        {
            public Run() : this(new MutationHarness
            {
                ChangedFiles = "tests/GenWave.TalkRules.Tests/Specs/Story569_ChatAndAdRulesMoved.cs\nsrc/GenWave.TalkRules/ReadMe.md\n",
            }) { }

            Run(MutationHarness harness) : base(harness, "--changed", "--base", harness.BaseCommit) { }
        }

        [Fact]
        public void OnlyTalkRulesPairsRun() =>
            Assert.Equal(MutationHarness.Pairs().Count(pair => pair.Suite == "GenWave.TalkRules.Tests"), run.Harness.Configs().Count);

        [Fact]
        public void TheFilterNamesTheFilesClass() =>
            Assert.Contains("FeatureChatAndAdRulesMoved", Filter(run.Harness), StringComparison.Ordinal);

        [Fact]
        public void OnlyChangesSinceTheBaseAreBroken() => Assert.Equal(run.Harness.BaseCommit, Target(run.Harness));

        [Fact]
        public void TheSummaryNamesTheTestThatCaughtNothing() => Assert.Contains("CatchesNothing", run.Harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void TheSummaryNamesTheTestThatWasNotChecked() => Assert.Contains("NeverReached", run.Harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void TheSummaryCountsTheTestsThatCaughtSomething() =>
            Assert.Matches(@"(?i)caught something\D*1\b", run.Harness.Summary());

        [Fact]
        public void TheSummaryCountsTheTestsThatCaughtNothing() =>
            Assert.Matches(@"(?i)caught nothing\D*1\b", run.Harness.Summary());

        [Fact]
        public void TheSummaryCountsTheTestsNotChecked() =>
            Assert.Matches(@"(?i)not checked\D*1\b", run.Harness.Summary());

        [Fact]
        public void TheSuiteIsNotAskedForItsTests() => Assert.False(run.Harness.ListedTests);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheReportOfAChange(ScenarioTheReportOfAChange.Run run) : IClassFixture<ScenarioTheReportOfAChange.Run>
    {
        public sealed class Run() : SharedRun(new MutationHarness { ChangedFiles = TalkRulesChange }, "--changed");

        [Fact]
        public void TheSummaryShowsNoScore() => Assert.DoesNotContain("score", run.Harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void TheResultHasNoScore() => Assert.Equal(JsonValueKind.Null,
            run.Harness.Result("GenWave.TalkRules.Tests", "GenWave.TalkRules").GetProperty("score").ValueKind);

        [Fact]
        public void TheSummarySaysOnlyTheChangedClassesRan() =>
            Assert.Contains("Only the changed test classes ran.", run.Harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void TheSurvivorInAnUnchangedFileIsLeftOut() =>
            Assert.DoesNotContain("Sample.cs:42", run.Harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void TheBaseIsOriginMain() => Assert.Equal(run.Harness.BaseCommit, Target(run.Harness));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheMutatedFileChangedToo(ScenarioTheMutatedFileChangedToo.Run run) : IClassFixture<ScenarioTheMutatedFileChangedToo.Run>
    {
        public sealed class Run() : SharedRun(new MutationHarness { ChangedFiles = TalkRulesChange + MutatedFile }, "--changed");

        [Fact]
        public void ItsSurvivorIsListed() => Assert.Contains("Sample.cs:42", run.Harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAClassNameThatStartsAnother(ScenarioAClassNameThatStartsAnother.Run run) : IClassFixture<ScenarioAClassNameThatStartsAnother.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesSpec }.Write(TalkRulesSpec, TestFile("FeatureFoo")), "--changed");

        [Fact]
        public void ItsOwnTestsAreMatched() => Assert.Contains(ClassTerms(run.Harness), term =>
            "Sample.Specs.FeatureFoo+ScenarioOne.Method".Contains(term, StringComparison.Ordinal));

        [Fact]
        public void TestsDirectlyInItAreMatched() => Assert.Contains(ClassTerms(run.Harness), term =>
            "Sample.Specs.FeatureFoo.Method".Contains(term, StringComparison.Ordinal));

        [Fact]
        public void TheLongerNameIsNotMatched() => Assert.DoesNotContain(ClassTerms(run.Harness), term =>
            "Sample.Specs.FeatureFooBar+ScenarioOne.Method".Contains(term, StringComparison.Ordinal));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAFileWithAByteOrderMarkAndWindowsLineEnds(ScenarioAFileWithAByteOrderMarkAndWindowsLineEnds.Run run) : IClassFixture<ScenarioAFileWithAByteOrderMarkAndWindowsLineEnds.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesSpec }
                .Write(TalkRulesSpec, "\uFEFF" + TestFile("FeatureFoo").ReplaceLineEndings("\r\n")),
            "--changed");

        [Fact]
        public void ItsClassIsNamed() => Assert.Contains("Sample.Specs.FeatureFoo+", ClassTerms(run.Harness));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAHostTestChanged(ScenarioAHostTestChanged.Run run) : IClassFixture<ScenarioAHostTestChanged.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = Spec }.Write(Spec, TestFile("FeatureFoo")), "--changed");

        const string Spec = "tests/GenWave.Host.Tests/Specs/Sample.cs";

        [Fact]
        public void OneRunCoversTheWholeProject() => Assert.False(Assert.Single(run.Harness.Configs()).TryGetProperty("mutate", out _));

        /// <summary>The map lists kinds to leave out for Host; a new test may only check wording.</summary>
        [Fact]
        public void NoKindOfChangeIsLeftOut() =>
            Assert.False(run.Harness.StartedConfigs()[0].TryGetProperty("ignore-mutations", out _));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioNewFilesNotInGit(ScenarioNewFilesNotInGit.Run run) : IClassFixture<ScenarioNewFilesNotInGit.Run>
    {
        /// <summary>One committed test file, two new ones, one git ignores and one that is no test.</summary>
        public sealed class Run() : SharedRun(
            new MutationHarness
            {
                ChangedFiles = TalkRulesChange,
                UntrackedFiles = "tests/GenWave.TalkRules.Tests/Specs/New.cs\ntests/GenWave.Core.Tests/New.cs\n" +
                    "tests/GenWave.Core.Tests/Ignored.cs\nnotes.txt\n",
            }.Write("tests/.gitignore", "Ignored.cs\n"),
            "--changed");

        [Fact]
        public void TheSummaryCountsThem() => Assert.Matches(@"not yet added to git[^\n]*\b2\.", run.Harness.Summary());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheBaseBranchMovedOn(ScenarioTheBaseBranchMovedOn.Run run) : IClassFixture<ScenarioTheBaseBranchMovedOn.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesChange }.ForkBase("next"), "--changed", "--base", "next");

        [Fact]
        public void TheTargetIsTheCommonCommit() => Assert.Equal(run.Harness.ForkPoint, Target(run.Harness));
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — the workflow
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioItsOwnWorkflow
    {
        [Fact]
        public void RunsOnPullRequests() => Assert.Matches(@"(?m)^  pull_request:", Workflow);

        [Fact]
        public void ThePrJobCallsTheRunner() => Assert.Matches(
            @"(?m)^        run: tools/mutation/run\.sh --changed --base HEAD\^1 --minutes 320 --out ""\$RUNNER_TEMP/mutation""$", Job("pr"));

        [Fact]
        public void ThePrJobRunsOnPullRequests() => Assert.Matches(@"(?m)^    if: github\.event_name == 'pull_request'$", Job("pr"));

        [Fact]
        public void TheOtherJobRunsWhenStartedByHand() =>
            Assert.Matches(@"(?m)^    if: github\.event_name == 'workflow_dispatch'$", Job("by-hand"));

        /// <summary>HEAD^1, the base of the pull request, is only there with the history.</summary>
        [Fact]
        public void ThePrJobChecksOutTheHistory() => Assert.Matches(@"(?m)^          fetch-depth: 0$", Job("pr"));

        [Theory]
        [InlineData("pr", "Show the summary")]
        [InlineData("pr", "Upload the reports")]
        [InlineData("by-hand", "Show the summary")]
        [InlineData("by-hand", "Upload the reports")]
        public void ReportsEvenWhenTheRunFails(string job, string step) =>
            Assert.Matches($@"(?m)^      - name: {step}\n        if: always\(\)$", Job(job));

        [Fact]
        public void NoFailureIsLetThrough() => Assert.DoesNotContain("continue-on-error", Workflow, StringComparison.Ordinal);

        [Fact]
        public void ThePrJobWritesTheJobSummary() => Assert.Contains("GITHUB_STEP_SUMMARY", Job("pr"), StringComparison.Ordinal);

        [Theory]
        [InlineData(".github/workflows/ci.yml")]
        [InlineData(".github/workflows/tests.yml")]
        [InlineData("tools/ci-tests.sh")]
        public void CiDoesNotStartStryker(string file) =>
            Assert.DoesNotMatch("(?i)stryker|tools/mutation", File.ReadAllText(Path.Combine(MutationHarness.Repo, file)));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioSafeForForks
    {
        [Fact]
        public void TheWorkflowOnlyReadsByDefault() => Assert.Matches(@"(?m)^permissions:\n  contents: read\n(?!  )", Workflow);

        [Theory]
        [InlineData("pr")]
        [InlineData("by-hand")]
        public void TheJobAsksForNoMore(string job) => Assert.DoesNotContain("permissions:", Job(job), StringComparison.Ordinal);

        [Fact]
        public void UsesNoSecrets() => Assert.DoesNotContain("secrets", Workflow, StringComparison.OrdinalIgnoreCase);

        /// <summary>That trigger runs a fork's pull request with the rights of this repository.</summary>
        [Fact]
        public void NeverRunsAsTheTargetRepository() => Assert.DoesNotContain("pull_request_target", Workflow, StringComparison.Ordinal);

        /// <summary>A value pasted into a script can run as part of it, so it goes through <c>env:</c>.</summary>
        [Fact]
        public void PastesNoValueIntoAScript() =>
            Assert.All(RunBlocks(), block => Assert.DoesNotContain("${{", block, StringComparison.Ordinal));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStartedByHand
    {
        static string Inputs => Regex.Match(Workflow, @"(?ms)^  workflow_dispatch:\n(.*?)(?=^\S|^  \S)").Groups[1].Value;

        [Theory]
        [InlineData("suite")]
        [InlineData("source")]
        [InlineData("slice")]
        public void TakesTheInput(string name) => Assert.Matches($@"(?m)^      {name}:", Inputs);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheRunEndsBeforeTheJob
    {
        static int NumberIn(string job, string pattern) =>
            int.Parse(Regex.Match(Job(job), pattern, RegexOptions.Multiline).Groups[1].Value, CultureInfo.InvariantCulture);

        /// <summary>The margin is for the steps before the run (25 minutes at worst) and after it.</summary>
        [Theory]
        [InlineData("pr")]
        [InlineData("by-hand")]
        public void TheRunsLimitLeavesTheJobTimeToReport(string job)
        {
            var timeout = NumberIn(job, @"^    timeout-minutes: (\d+)$");

            // GitHub ends a job at 360, whatever it asks for.
            Assert.InRange(timeout, 1, 360);
            Assert.InRange(timeout - NumberIn(job, @"tools/mutation/run\.sh .*--minutes (\d+)"), 30, 360);
        }
    }

    // ---------------------------------------------------------------------
    // THE SCRIPTS, run as GitHub runs a run: block that names no shell: bash -e.
    // ---------------------------------------------------------------------

    /// <summary>Runs a step's script in <paramref name="temp"/>, which is also its <c>RUNNER_TEMP</c>.</summary>
    static int RunScript(string job, string step, string temp, params (string Name, string Value)[] environment)
    {
        var file = Path.Combine(temp, "step.sh");
        File.WriteAllText(file, $"set -e\ncd '{temp}'\n{Script(job, step)}");

        var variables = environment.ToDictionary(pair => pair.Name, pair => pair.Value);
        variables["RUNNER_TEMP"] = temp;
        return ScriptProcess.RunWithEmptyEnvironment(file, ScriptProcess.MakeBinDir(), variables).ExitCode;
    }

    /// <summary>Runs the by-hand job's run step over a stub <c>run.sh</c> that notes its arguments.</summary>
    static (int ExitCode, string[] Arguments, string RunnerTemp) StartByHand(string source, string slice, int runnerExit = 0)
    {
        var temp = TempDir.CreateForProcessLifetime();
        Directory.CreateDirectory(Path.Combine(temp, "tools", "mutation"));
        ScriptProcess.AddStub(Path.Combine(temp, "tools", "mutation"), "run.sh", $"printf '%s\\n' \"$@\" > arguments\nexit {runnerExit}");

        var exitCode = RunScript("by-hand", "Run the suite", temp, ("SUITE", "A.Tests"), ("SOURCE", source), ("SLICE", slice));
        return (exitCode, File.ReadAllLines(Path.Combine(temp, "arguments")), temp);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheRunStartedByHand
    {
        [Fact]
        public void PassesTheSuiteAlone()
        {
            var run = StartByHand(source: "", slice: "");

            Assert.Equal(["--suite", "A.Tests", "--minutes", "320", "--out", $"{run.RunnerTemp}/mutation"], run.Arguments);
        }

        [Fact]
        public void PassesTheSourceAndTheSlice()
        {
            var run = StartByHand(source: "src/A", slice: "3");

            Assert.Equal(
                ["--suite", "A.Tests", "--source", "src/A", "--slice", "3", "--minutes", "320", "--out", $"{run.RunnerTemp}/mutation"],
                run.Arguments);
        }

        [Fact]
        public void KeepsTheRunnersExitCode() => Assert.Equal(7, StartByHand(source: "", slice: "", runnerExit: 7).ExitCode);
    }

    /// <summary>Runs the summary step of a job over a <c>summary.md</c> of that content, or none.</summary>
    static (int ExitCode, string Shown) ShowSummary(string job, string? summary)
    {
        var temp = TempDir.CreateForProcessLifetime();
        var shown = Path.Combine(temp, "shown.md");
        if (summary is not null)
        {
            Directory.CreateDirectory(Path.Combine(temp, "mutation"));
            File.WriteAllText(Path.Combine(temp, "mutation", "summary.md"), summary);
        }

        var exitCode = RunScript(job, "Show the summary", temp, ("GITHUB_STEP_SUMMARY", shown));
        return (exitCode, File.ReadAllText(shown));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheSummaryStep
    {
        [Theory]
        [InlineData("pr")]
        [InlineData("by-hand")]
        public void ShowsTheWholeSummary(string job) => Assert.Equal("# Report\n", ShowSummary(job, "# Report\n").Shown);

        [Theory]
        [InlineData("pr")]
        [InlineData("by-hand")]
        public void SaysSoWhenThereIsNone(string job) =>
            Assert.Contains("No summary was written", ShowSummary(job, null).Shown, StringComparison.Ordinal);

        [Theory]
        [InlineData("pr")]
        [InlineData("by-hand")]
        public void DoesNotFail(string job) => Assert.Equal(0, ShowSummary(job, "# Report\n").ExitCode);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioNoTestClassChanged(ScenarioNoTestClassChanged.Run run) : IClassFixture<ScenarioNoTestClassChanged.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = "README.md\nsrc/GenWave.Core/Sample.cs\n" }, "--changed");

        [Fact]
        public void ExitsZero() => Assert.Equal(0, run.Result.ExitCode);

        [Fact]
        public void TheSummarySaysThereWasNothingToCheck() => Assert.Contains("nothing to check", run.Harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void StrykerDoesNotStart() => Assert.Empty(run.Harness.Configs());

        [Fact]
        public void TheSummaryDoesNotSayThatClassesRan() =>
            Assert.DoesNotContain("changed test classes ran", run.Harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOnlyScriptTestsChanged(ScenarioOnlyScriptTestsChanged.Run run) : IClassFixture<ScenarioOnlyScriptTestsChanged.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = "tests/GenWave.Host.Tests/Specs/Story589_AVerdictForEveryTest.cs\n" }, "--changed");

        [Fact]
        public void TheSummarySaysThereWasNothingToCheck() => Assert.Contains("nothing to check", run.Harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void StrykerDoesNotStart() => Assert.Empty(run.Harness.Configs());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioATestThatCatchesNothing(ScenarioATestThatCatchesNothing.Run run) : IClassFixture<ScenarioATestThatCatchesNothing.Run>
    {
        public sealed class Run() : SharedRun(new MutationHarness { ChangedFiles = TalkRulesChange }, "--changed");

        [Fact]
        public void DoesNotFailTheJob() => Assert.Equal(0, run.Result.ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOnlyAHelperWithoutTestsChanged(ScenarioOnlyAHelperWithoutTestsChanged.Run run) : IClassFixture<ScenarioOnlyAHelperWithoutTestsChanged.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = Helper }.Write(Helper, "namespace Sample.Fixtures;\n\npublic sealed class Helper;\n"),
            "--changed");

        const string Helper = "tests/GenWave.TalkRules.Tests/Fixtures/Helper.cs";

        [Fact]
        public void TheSummarySaysThereWasNothingToCheck() => Assert.Contains("nothing to check", run.Harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void StrykerDoesNotStart() => Assert.Empty(run.Harness.Configs());

        [Fact]
        public void TheToolsAreNotRestored() => Assert.False(run.Harness.RestoredTools);
    }

    /// <summary>A file of Integration tests, say: only Stryker finds out that nothing is left to run.</summary>
    [Trait("Category", "Script")]
    public sealed class ScenarioNoTestIsLeftToRun(ScenarioNoTestIsLeftToRun.Run run) : IClassFixture<ScenarioNoTestIsLeftToRun.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesChange, NoTestMatches = true }, "--changed");

        [Fact]
        public void ExitsZero() => Assert.Equal(0, run.Result.ExitCode);

        [Fact]
        public void TheSummarySaysThereWasNothingToCheck() => Assert.Contains("nothing to check", run.Harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void TheSummaryDoesNotSayThatClassesRan() =>
            Assert.DoesNotContain("changed test classes ran", run.Harness.Summary(), StringComparison.Ordinal);

        [Fact]
        public void TheListingLeavesOutIntegrationAndScriptTests() =>
            Assert.Contains("--filter Category!=Integration&Category!=Script", run.Harness.Listings(), StringComparison.Ordinal);

        [Fact]
        public void TheListingDoesNotBuild() => Assert.Contains("--no-build", run.Harness.Listings(), StringComparison.Ordinal);
    }

    /// <summary>Stryker says the same when the test setup is broken.</summary>
    [Trait("Category", "Script")]
    public sealed class ScenarioTheSuiteListsNoTest(ScenarioTheSuiteListsNoTest.Run run) : IClassFixture<ScenarioTheSuiteListsNoTest.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesChange, NoTestMatches = true, SuiteListsNothing = true }, "--changed");

        [Fact]
        public void ExitsOne() => Assert.Equal(1, run.Result.ExitCode);

        [Fact]
        public void TheSummarySaysStrykerFailed() => Assert.Contains("Stryker failed", run.Harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheSuiteCannotBeListed(ScenarioTheSuiteCannotBeListed.Run run) : IClassFixture<ScenarioTheSuiteCannotBeListed.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesChange, NoTestMatches = true, ListingFails = true }, "--changed");

        [Fact]
        public void ExitsOne() => Assert.Equal(1, run.Result.ExitCode);

        [Fact]
        public void TheSummarySaysStrykerFailed() => Assert.Contains("Stryker failed", run.Harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStoppedWhileListingTheSuite(ScenarioStoppedWhileListingTheSuite.Run run) : IClassFixture<ScenarioStoppedWhileListingTheSuite.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesChange, NoTestMatches = true, StoppedWhileListing = true }, "--changed");

        [Fact]
        public void TheListingIsStoppedToo() => Assert.True(run.Harness.ListingWasStopped);

        [Fact]
        public void Exits130() => Assert.Equal(130, run.Result.ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioNoTestIsLeftToRunOutsideAChange
    {
        readonly MutationHarness harness = new() { NoTestMatches = true };
        readonly int exitCode;

        public ScenarioNoTestIsLeftToRunOutsideAChange() => exitCode = harness.Run("--suite", "GenWave.TalkRules.Tests").ExitCode;

        [Fact]
        public void IsStillAFailure() => Assert.Equal(1, exitCode);

        [Fact]
        public void TheSummarySaysStrykerFailed() => Assert.Contains("Stryker failed", harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAnUnknownBase(ScenarioAnUnknownBase.Run run) : IClassFixture<ScenarioAnUnknownBase.Run>
    {
        public sealed class Run() : SharedRun(new MutationHarness(), "--changed", "--base", "nope");

        [Fact]
        public void ExitsTwo() => Assert.Equal(2, run.Result.ExitCode);

        [Fact]
        public void SaysSoOnOneLine() => Assert.Matches(@"\A[^\n]+\n?\z", run.Result.StdErr);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioChangedTogetherWithASuite
    {
        readonly int exitCode = new MutationHarness().Run("--changed", "--suite", "GenWave.TalkRules.Tests").ExitCode;

        [Fact]
        public void ExitsTwo() => Assert.Equal(2, exitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAnOddlyNamedFile(ScenarioAnOddlyNamedFile.Run run) : IClassFixture<ScenarioAnOddlyNamedFile.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { OddlyNamedChange = Spec }.Write(Spec, TestFile("FeatureFoo")), "--changed");

        const string Spec = "tests/GenWave.TalkRules.Tests/Specs/a \"b\"\n$(touch pwned) *.cs";

        [Fact]
        public void ItsClassIsNamed() => Assert.Contains("Sample.Specs.FeatureFoo+", ClassTerms(run.Harness));

        /// <summary>The script runs from the real repository root, where a run command would leave its file.</summary>
        [Fact]
        public void NothingInTheNameRuns() => Assert.False(
            File.Exists(Path.Combine(MutationHarness.Repo, "pwned")) || File.Exists(Path.Combine(run.Harness.Checkout, "pwned")));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStrykerCrashesInAChange(ScenarioStrykerCrashesInAChange.Run run) : IClassFixture<ScenarioStrykerCrashesInAChange.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesChange, StrykerExitCode = "1" }, "--changed");

        [Fact]
        public void ExitsOne() => Assert.Equal(1, run.Result.ExitCode);

        [Fact]
        public void TheSummarySaysStrykerFailed() => Assert.Contains("Stryker failed", run.Harness.Summary(), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAChangedFileWithoutAReadableNamespace(ScenarioAChangedFileWithoutAReadableNamespace.Run run) : IClassFixture<ScenarioAChangedFileWithoutAReadableNamespace.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = TalkRulesSpec }.Write(TalkRulesSpec, $$"""
                namespace Sample.Specs
                {
                    public sealed class FeatureFoo
                    {
                        {{FactAttributeLine}}
                        public void Method() { }
                    }
                }
                """),
            "--changed");

        [Fact]
        public void TheSummaryCountsIt() => Assert.Matches(@"no readable namespace and class[^\n]*\b1\.", run.Harness.Summary());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAChangedSymbolicLink(ScenarioAChangedSymbolicLink.Run run) : IClassFixture<ScenarioAChangedSymbolicLink.Run>
    {
        public sealed class Run() : SharedRun(
            new MutationHarness { ChangedFiles = $"{TalkRulesSpec}\n{Linked}\n" }
                .Write(TalkRulesSpec, TestFile("FeatureFoo"))
                .Write("Elsewhere.cs", TestFile("FeatureElsewhere"))
                .Link(Linked, "Elsewhere.cs"),
            "--changed");

        const string Linked = "tests/GenWave.TalkRules.Tests/Specs/Linked.cs";

        [Fact]
        public void ItIsNotRead() => Assert.DoesNotContain("Sample.Specs.FeatureElsewhere+", ClassTerms(run.Harness));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioALinkedWorktree(ScenarioALinkedWorktree.Run run) : IClassFixture<ScenarioALinkedWorktree.Run>
    {
        public sealed class Run() : SharedRun(new MutationHarness { FromLinkedWorktree = true }, "--changed");

        [Fact]
        public void ExitsTwo() => Assert.Equal(2, run.Result.ExitCode);

        [Fact]
        public void SaysWhereToRunItInstead() => Assert.Contains("main checkout or in a clone", run.Result.StdErr, StringComparison.Ordinal);

        [Fact]
        public void SaysSoOnOneLine() => Assert.Matches(@"\A[^\n]+\n?\z", run.Result.StdErr);
    }
}
