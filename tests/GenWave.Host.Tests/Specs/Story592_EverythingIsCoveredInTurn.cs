// STORY-592 — Everything is covered in turn (SPEC F223.15, F223.16 · PLAN T850)
//
// BDD specification — xUnit. Drives tools/mutation/nightly_matrix.sh, the script the scheduled job calls,
// and pins the scheduled jobs of .github/workflows/mutation.yml. Their scripts are also run.
// Contract: `nightly_matrix.sh <yyyy-mm-dd>` prints one line, a JSON array of {suite, source, slice, slices}.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureEverythingIsCoveredInTurn
{
    sealed record NightRun(string Suite, string Source, int Slice, int Slices);

    sealed record SplitPair(string Suite, string Source, int Slices, int PerNight)
    {
        public int Round => (Slices + PerNight - 1) / PerNight;
    }

    static string Script => Path.Combine(MutationHarness.Repo, "tools", "mutation", "nightly_matrix.sh");

    static (int ExitCode, string StdOut, string StdErr) Run(params string[] args) =>
        ScriptProcess.Run(Script, ScriptProcess.MakeBinDir("jq"), null, null, args);

    static IReadOnlyList<NightRun> Night(string date)
    {
        using var document = JsonDocument.Parse(Run(date).StdOut);
        return document.RootElement.EnumerateArray().Select(entry => new NightRun(
            entry.GetProperty("suite").GetString() ?? "", entry.GetProperty("source").GetString() ?? "",
            entry.GetProperty("slice").GetInt32(), entry.GetProperty("slices").GetInt32())).ToList();
    }

    static IReadOnlyList<SplitPair> SplitPairs()
    {
        using var map = JsonDocument.Parse(File.ReadAllText(Path.Combine(MutationHarness.Repo, "tools", "mutation", "suites.json")));
        return map.RootElement.GetProperty("suites").EnumerateArray().SelectMany(suite =>
            suite.GetProperty("sources").EnumerateArray().Where(pair => pair.GetProperty("slices").GetInt32() > 1).Select(pair => new SplitPair(
                suite.GetProperty("tests").GetString() ?? "", pair.GetProperty("project").GetString() ?? "",
                pair.GetProperty("slices").GetInt32(), pair.GetProperty("perNight").GetInt32()))).ToList();
    }

    static IEnumerable<int> SlicesOf(SplitPair pair, IEnumerable<NightRun> runs) =>
        runs.Where(run => run.Suite == pair.Suite && run.Source == pair.Source).Select(run => run.Slice);

    // ---------------------------------------------------------------------
    // HAPPY PATH — the list
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioOneNight
    {
        readonly IReadOnlyList<NightRun> night = Night("2027-01-04");

        [Fact]
        public void EverySingleSlicePairIsInTheList() => Assert.Empty(MutationHarness.Pairs().Where(pair => pair.Slices == 1)
            .Select(pair => new NightRun(pair.Suite, pair.Source, 1, 1)).Except(night));

        [Fact]
        public void EverySplitSuiteHasItsSlicesForTheNight() => Assert.All(SplitPairs(), pair =>
            Assert.Equal(pair.PerNight, SlicesOf(pair, night).Distinct().Count()));

        [Fact]
        public void NoRunIsListedTwiceOrBeyondThoseOfTheNight() => Assert.Equal(
            MutationHarness.Pairs().Count(pair => pair.Slices == 1) + SplitPairs().Sum(pair => pair.PerNight),
            night.Distinct().Count() == night.Count ? night.Count : -1);

        [Fact]
        public void EachRunSaysHowManySlicesItsPairHas() => Assert.All(night, run =>
            Assert.Equal(MutationHarness.Pairs().Single(pair => (pair.Suite, pair.Source) == (run.Suite, run.Source)).Slices, run.Slices));

        /// <summary>The job writes it as one <c>name=value</c> line of <c>GITHUB_OUTPUT</c>.</summary>
        [Fact]
        public void TheListIsOneLine() => Assert.Matches(@"\A\[[^\n]+\]\n\z", Run("2027-01-04").StdOut);

        [Fact]
        public void TheSameDateGivesTheSameList() => Assert.Equal(night, Night("2027-01-04"));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAFullRound
    {
        /// <summary>The first crosses a month and a year, where counting by day of the month would skip or repeat.</summary>
        [Theory]
        [InlineData("2026-12-29")]
        [InlineData("2027-02-26")]
        [InlineData("2028-02-27")]
        [InlineData("1970-01-01")]
        public void EverySliceOfEverySplitSuiteRuns(string firstNight)
        {
            var pairs = SplitPairs();
            var start = DateOnly.ParseExact(firstNight, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var nights = Enumerable.Range(0, pairs.Max(pair => pair.Round))
                .Select(day => Night(start.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).ToList();

            Assert.All(pairs, pair => Assert.Equal(
                Enumerable.Range(1, pair.Slices), SlicesOf(pair, nights.Take(pair.Round).SelectMany(night => night)).Distinct().Order()));
        }
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — the scheduled jobs
    // ---------------------------------------------------------------------

    static string Plan => MutationWorkflow.Job("plan");

    static string Nightly => MutationWorkflow.Job("nightly");

    [Trait("Category", "Script")]
    public sealed class ScenarioTheSchedule
    {
        [Fact]
        public void StartsAfterTheMainNightly()
        {
            var hour = Regex.Match(MutationWorkflow.Text, @"(?m)^  schedule:\n    - cron: ""\d+ (\d+) \* \* \*""$").Groups[1].Value;

            Assert.InRange(int.Parse(hour, CultureInfo.InvariantCulture), 4, 23);
        }

        [Fact]
        public void TheListIsMadeForTheScheduleAndForAStartWithoutASuite() => Assert.Matches(
            @"(?m)^    if: github\.event_name == 'schedule' \|\| \(github\.event_name == 'workflow_dispatch' && inputs\.suite == ''\)$", Plan);

        [Fact]
        public void TheSuiteMayBeLeftEmpty() => Assert.DoesNotContain("required:", MutationWorkflow.Text, StringComparison.Ordinal);

        [Fact]
        public void TheListIsPassedOn() => Assert.Matches(
            @"(?m)^    outputs:\n      matrix: \$\{\{ steps\.list\.outputs\.matrix \}\}$", Plan);

        [Fact]
        public void TheStepThatMakesTheListHasThatId() => Assert.Matches(
            @"(?m)^      - name: Take tonight's list\n        id: list$", Plan);

        [Fact]
        public void TheRunsWaitForTheList() => Assert.Matches(@"(?m)^    needs: plan$", Nightly);

        [Fact]
        public void ThereIsOneJobForEachRunOfTheList() => Assert.Matches(
            @"(?m)^      matrix:\n        include: \$\{\{ fromJSON\(needs\.plan\.outputs\.matrix\) \}\}$", Nightly);

        [Fact]
        public void OneFailedPairDoesNotStopTheOthers() => Assert.Matches(@"(?m)^      fail-fast: false$", Nightly);

        [Fact]
        public void LeavesRunnersFreeForPullRequests() => Assert.Matches(@"(?m)^      max-parallel: 10$", Nightly);

        /// <summary>A pull request skips the job, and GitHub then shows a name of its own unfilled.</summary>
        [Fact]
        public void HasNoNameOfItsOwn() => Assert.DoesNotMatch(@"(?m)^    name:", Nightly);

        [Theory]
        [InlineData("SUITE", "suite")]
        [InlineData("SOURCE", "source")]
        [InlineData("SLICE", "slice")]
        [InlineData("SLICES", "slices")]
        public void EachValueComesFromItsOwnFieldOfTheList(string variable, string field) =>
            Assert.Matches($@"(?m)^          {variable}: \$\{{\{{ matrix\.{field} \}}\}}$", Nightly);

        [Theory]
        [InlineData(@"uses: actions/setup-dotnet@v6")]
        [InlineData(@"uses: \./\.github/actions/install-apt-packages")]
        public void SetsUpAsARunStartedByHandDoes(string line)
        {
            Assert.Matches($@"(?m)^ +(- )?{line}$", MutationWorkflow.Job("by-hand"));
            Assert.Matches($@"(?m)^ +(- )?{line}$", Nightly);
        }
    }

    static (int ExitCode, string[] Arguments, string RunnerTemp) StartNightly(string slice, string slices, int runnerExit = 0)
    {
        var temp = TempDir.CreateForProcessLifetime();
        Directory.CreateDirectory(Path.Combine(temp, "tools", "mutation"));
        ScriptProcess.AddStub(Path.Combine(temp, "tools", "mutation"), "run.sh", $"printf '%s\\n' \"$@\" > arguments\nexit {runnerExit}");

        var exitCode = MutationWorkflow.RunScript(MutationWorkflow.Script(Nightly, "Run the suite"), temp,
            ("SUITE", "A.Tests"), ("SOURCE", "src/A"), ("SLICE", slice), ("SLICES", slices)).ExitCode;
        return (exitCode, File.ReadAllLines(Path.Combine(temp, "arguments")), temp);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioARunOfTheList
    {
        [Fact]
        public void OfASplitSuiteNamesItsSlice()
        {
            var run = StartNightly(slice: "3", slices: "8");

            Assert.Equal(
                ["--suite", "A.Tests", "--source", "src/A", "--slice", "3", "--minutes", "320", "--out", $"{run.RunnerTemp}/mutation"],
                run.Arguments);
        }

        /// <summary>With <c>--slice</c> the summary would say that other slices were not run.</summary>
        [Fact]
        public void OfAWholeSuiteNamesNoSlice()
        {
            var run = StartNightly(slice: "1", slices: "1");

            Assert.Equal(
                ["--suite", "A.Tests", "--source", "src/A", "--minutes", "320", "--out", $"{run.RunnerTemp}/mutation"],
                run.Arguments);
        }

        [Fact]
        public void KeepsTheRunnersExitCode() => Assert.Equal(7, StartNightly(slice: "1", slices: "1", runnerExit: 7).ExitCode);
    }

    /// <summary>Runs the plan job's step over a stub <c>nightly_matrix.sh</c>.</summary>
    static (int ExitCode, string Output) TakeTheList(string stub)
    {
        var temp = TempDir.CreateForProcessLifetime();
        var output = Path.Combine(temp, "output");
        File.WriteAllText(output, "");
        Directory.CreateDirectory(Path.Combine(temp, "tools", "mutation"));
        ScriptProcess.AddStub(Path.Combine(temp, "tools", "mutation"), "nightly_matrix.sh", stub);

        var exitCode = MutationWorkflow.RunScript(MutationWorkflow.Script(Plan, "Take tonight's list"), temp,
            ("GITHUB_OUTPUT", output)).ExitCode;
        return (exitCode, File.ReadAllText(output));
    }

    static string UtcToday() => DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Trait("Category", "Script")]
    public sealed class ScenarioTakingTonightsList
    {
        /// <summary>The day may change while the step runs, so either one is right.</summary>
        [Fact]
        public void AsksForTodayInUtcAndPassesTheListOn()
        {
            var before = UtcToday();
            var output = TakeTheList("echo \"list of $1\"").Output;

            Assert.Contains(output, new[] { $"matrix=list of {before}\n", $"matrix=list of {UtcToday()}\n" });
        }

        [Fact]
        public void FailsWhenTheScriptDoes() => Assert.NotEqual(0, TakeTheList("exit 2").ExitCode);
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — what each job attaches
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioTheAttachedFiles
    {
        static string UploadStep(string name) => Regex.Match(MutationWorkflow.PublishAction,
            $@"(?m)^    - name: {name}\n(?:      .*(?:\n|\z))+").Value;

        /// <summary>The job's number keeps the names apart; a source would put a "/" in them.</summary>
        [Theory]
        [InlineData("reports-name", "mutation-reports-")]
        [InlineData("result-name", "mutation-result-")]
        public void EachNightlyJobHasNamesOfItsOwn(string input, string prefix) => Assert.Matches(
            $@"(?m)^          {input}: {prefix}\$\{{\{{ matrix\.suite \}}\}}-\$\{{\{{ strategy\.job-index \}}\}}$", Nightly);

        [Theory]
        [InlineData("Upload the reports", "reports-name", 7)]
        [InlineData("Upload the result", "result-name", 30)]
        public void IsNamedByTheCallerAndKeptForDays(string step, string input, int days)
        {
            Assert.Matches($@"(?m)^        name: \$\{{\{{ inputs\.{input} \}}\}}$", UploadStep(step));
            Assert.Matches($@"(?m)^        retention-days: {days}$", UploadStep(step));
            Assert.Matches(@"(?m)^      uses: actions/upload-artifact@v7$", UploadStep(step));
        }

        /// <summary>The wildcard keeps the folders of suite and source inside the artifact.</summary>
        [Fact]
        public void TheSecondOneIsTheResultAlone() => Assert.Matches(
            @"(?m)^        path: \$\{\{ runner\.temp \}\}/mutation/\*\*/result\.json$", UploadStep("Upload the result"));

        [Fact]
        public void AJobThatNamesNoResultAttachesNone() => Assert.Matches(
            @"(?m)^      if: always\(\) && inputs\.result-name != ''$", UploadStep("Upload the result"));
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — what GitHub only warns about, or finds out in the night
    // ---------------------------------------------------------------------

    /// <summary>The inputs the composite action declares, and whether each has a default.</summary>
    static IReadOnlyDictionary<string, bool> DeclaredInputs()
    {
        var block = Regex.Match(MutationWorkflow.PublishAction, @"(?m)^inputs:\n(?<inputs>(?:  .*\n)+)").Groups["inputs"].Value;
        return Regex.Matches(block, @"(?m)^  (?<name>[\w-]+):\n(?<body>(?:    .*\n)*)")
            .ToDictionary(input => input.Groups["name"].Value, input => Regex.IsMatch(input.Groups["body"].Value, @"(?m)^    default:"));
    }

    /// <summary>The names each calling step of a job passes in <c>with:</c>.</summary>
    static IReadOnlyList<string> PassedInputs(string job) =>
        Regex.Match(MutationWorkflow.Job(job),
                @"(?m)^        uses: \./\.github/actions/publish-mutation-report\n        with:\n(?<with>(?:          .*(?:\n|\z))+)")
            .Groups["with"].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':')[0].Trim()).ToList();

    [Trait("Category", "Script")]
    public sealed class ScenarioCallingThePublishAction
    {
        [Theory]
        [InlineData("pr")]
        [InlineData("by-hand")]
        [InlineData("nightly")]
        public void PassesOnlyInputsTheActionDeclares(string job) => Assert.Empty(PassedInputs(job).Except(DeclaredInputs().Keys));

        [Theory]
        [InlineData("pr")]
        [InlineData("by-hand")]
        [InlineData("nightly")]
        public void PassesEveryInputWithoutADefault(string job) =>
            Assert.Empty(DeclaredInputs().Where(input => !input.Value).Select(input => input.Key).Except(PassedInputs(job)));

        [Fact]
        public void EveryScriptOfTheActionNamesItsShell() => Assert.All(
            Regex.Matches(MutationWorkflow.PublishAction, @"(?m)^    - .*\n(?:      .*(?:\n|\z))*")
                .Select(step => step.Value).Where(step => Regex.IsMatch(step, @"(?m)^      run:")),
            step => Assert.Matches(@"(?m)^      shell: bash$", step));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheStepsThatMustAlwaysRun
    {
        [Theory]
        [InlineData("pr", "Run the changed test classes")]
        [InlineData("by-hand", "Run the suite")]
        [InlineData("nightly", "Run the suite")]
        [InlineData("plan", "Refuse a source or a slice without a suite")]
        public void HasNoConditionOfItsOwn(string job, string step)
        {
            var found = Regex.Match(MutationWorkflow.Job(job), $@"(?m)^      - name: {step}\n(?:        .*(?:\n|\z))+");

            Assert.True(found.Success, $"the job {job} has no step named {step}");
            Assert.DoesNotMatch(@"(?m)^        if:", found.Value);
        }
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheScriptsTheJobsCall
    {
        /// <summary>The jobs call them by path, so without the bit they fail only on GitHub.</summary>
        [Theory]
        [InlineData("nightly_matrix.sh")]
        [InlineData("run.sh")]
        public void CanBeExecuted(string script)
        {
            // Always so here; the check is what lets the platform analyzer accept the call below.
            if (!OperatingSystem.IsWindows())
                Assert.True(File.GetUnixFileMode(Path.Combine(MutationHarness.Repo, "tools", "mutation", script))
                    .HasFlag(UnixFileMode.UserExecute));
        }
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioABadDate
    {
        [Theory]
        [InlineData("tomorrow")]
        [InlineData("tomorrow-ish")]
        [InlineData("2027-1-4")]
        [InlineData("20270104")]
        [InlineData("2027-01-04T00:00")]
        [InlineData("2027-02-30")]
        [InlineData("2027-02-29")]
        [InlineData("2027-13-01")]
        [InlineData("1969-12-31")]
        [InlineData("")]
        public void ExitsTwo(string date) => Assert.Equal(2, Run(date).ExitCode);

        [Fact]
        public void SaysHowToCallIt() => Assert.Contains("usage:", Run("tomorrow").StdErr, StringComparison.Ordinal);

        [Fact]
        public void PrintsNoList() => Assert.Empty(Run("2027-02-30").StdOut);

        [Fact]
        public void NoDateExitsTwo() => Assert.Equal(2, Run().ExitCode);

        [Fact]
        public void ASecondArgumentExitsTwo() => Assert.Equal(2, Run("2027-01-04", "2027-01-05").ExitCode);
    }

    static (int ExitCode, string StdOut, string StdErr) CheckTheInputs(string source, string slice) => MutationWorkflow.RunScript(
        MutationWorkflow.Script(Plan, "Refuse a source or a slice without a suite"), TempDir.CreateForProcessLifetime(),
        ("SOURCE", source), ("SLICE", slice));

    [Trait("Category", "Script")]
    public sealed class ScenarioASourceOrASliceWithoutASuite
    {
        [Theory]
        [InlineData("src/A", "")]
        [InlineData("", "3")]
        public void Fails(string source, string slice) => Assert.Equal(1, CheckTheInputs(source, slice).ExitCode);

        [Fact]
        public void SaysWhy() => Assert.Contains("needs a suite", CheckTheInputs("src/A", "").StdOut, StringComparison.Ordinal);

        [Fact]
        public void NeitherOfThemPasses() => Assert.Equal(0, CheckTheInputs("", "").ExitCode);

        [Theory]
        [InlineData("SOURCE", "source")]
        [InlineData("SLICE", "slice")]
        public void ChecksWhatWasTypedIn(string variable, string input) =>
            Assert.Matches($@"(?m)^          {variable}: \$\{{\{{ inputs\.{input} \}}\}}$", Plan);
    }
}
