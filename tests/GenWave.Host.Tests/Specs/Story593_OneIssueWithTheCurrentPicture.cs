// STORY-593 — One issue with the current picture (SPEC F223.17, F223.18 · PLAN T851)
//
// BDD specification — xUnit. Drives tools/mutation/mutation_issue.sh with a scripted `gh`.
// Contract: `mutation_issue.sh <results dir>` reads every result.json below the folder, old and new:
// {suite, source, slice, slices, date, finished, score, caught, nothing, notChecked}.
// The slice counts come from the real tools/mutation/suites.json. The run on GitHub (AC7) is T852.

using System.Globalization;
using System.Text;
using System.Text.Json;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureOneIssueWithTheCurrentPicture
{
    const string Host = "GenWave.Host.Tests";
    const string Core = "GenWave.Core.Tests";
    const string Tts = "GenWave.Tts.Tests";

    sealed record Result(string Suite, string Source, int Slice, int Slices, string Date, bool Finished, double? Score,
        string[] Caught, string[] Nothing, string[] NotChecked);

    static Result CoreResult(string date, double? score, bool finished = true, params string[] nothing) =>
        new(Core, "src/GenWave.Core", 1, 1, date, finished, score, [], nothing, []);

    static Result CoreCaught(string date, params string[] caught) =>
        new(Core, "src/GenWave.Core", 1, 1, date, true, 80, caught, [], []);

    static Result TtsResult(string source, string[] caught, string[] nothing) =>
        new(Tts, source, 1, 1, "2027-01-04", true, 70, caught, nothing, []);

    static int HostSlices => MutationHarness.Pairs().Single(pair => pair.Suite == Host).Slices;

    static Result HostResult(int slice, string date, string[] caught, string[] nothing, bool finished = true) =>
        new(Host, "src/GenWave.Host", slice, HostSlices, date, finished, null, caught, nothing, []);

    static string LeftOutLine(int count) => string.Create(CultureInfo.InvariantCulture, $"{count} more names left out");

    static string Json(Result result) => JsonSerializer.Serialize(result, JsonSerializerOptions.Web);

    static string[] Names(int count, string stem) =>
        [.. Enumerable.Range(1, count).Select(n => $"GenWave.Core.Tests.Specs.{stem}+ScenarioNumber{n:D5}.CatchesNothing")];

    /// <summary>
    /// Logs every call and keeps the text of the last body. MUTATION_STUB_FAILS names one call that
    /// fails, such as "issue list". Like gh, the list is newest first and no longer than --limit.
    /// </summary>
    const string GhStub = """
        printf 'gh %s\n' "$*" >> "$MUTATION_STUB_DIR/gh.log"
        [ "${1-} ${2-}" != "${MUTATION_STUB_FAILS:-}" ] || exit 4
        case "$*" in
          "issue list"*)
            if [ -n "${MUTATION_STUB_LIST_ANSWER+set}" ]; then printf '%s' "$MUTATION_STUB_LIST_ANSWER"; else
              limit=30
              while [ $# -gt 0 ]; do [ "$1" != --limit ] || limit=$2; shift; done
              printf '%s' "${MUTATION_STUB_OPEN_ISSUES:-}" |
                jq -R -s -c --argjson limit "$limit" 'split(",") | map({number: tonumber}) | sort_by(-.number) | .[:$limit]'
            fi ;;
          "issue create"*|"issue edit"*)
            while [ $# -gt 0 ]; do
              case "$1" in
                --body-file|-F) cat "$2" > "$MUTATION_STUB_DIR/body.md"; shift ;;
                --body|-b) printf '%s' "$2" > "$MUTATION_STUB_DIR/body.md"; shift ;;
              esac
              shift
            done ;;
        esac
        """;

    /// <summary>One run of the script. Each file sits as deep as T852's downloads, in the order given.</summary>
    sealed class IssueRun
    {
        readonly string stubDir = TempDir.CreateForProcessLifetime();

        public int ExitCode { get; }
        public string StdErr { get; }
        public string[] Calls => File.Exists(Path.Combine(stubDir, "gh.log")) ? File.ReadAllLines(Path.Combine(stubDir, "gh.log")) : [];
        public string[] IssueCalls => [.. Calls.Where(call => call.StartsWith("gh issue", StringComparison.Ordinal))
            .Select(call => string.Join(' ', call.Split(' ').Take(3)))];
        public string Body => File.Exists(Path.Combine(stubDir, "body.md")) ? File.ReadAllText(Path.Combine(stubDir, "body.md")) : "";
        public string[] Lines => Body.Split('\n');
        public string Row(params string[] parts) =>
            Lines.FirstOrDefault(line => line.StartsWith('|') && parts.All(part => line.Contains(part, StringComparison.Ordinal))) ?? "";

        /// <summary>The cells of the one row holding every part.</summary>
        public string[] Cells(params string[] parts) => Row(parts).Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        public string Heading(string suite) => Lines.FirstOrDefault(line => IsHeadingOf(line, suite)) ?? "";

        /// <summary>The names listed under one test project, without their indent.</summary>
        public string[] Listed(string suite) => [.. Section(suite).Skip(1)
            .TakeWhile(line => line.StartsWith("    ", StringComparison.Ordinal)).Select(line => line[4..])];

        /// <summary>The line saying how many names one test project had cut, or nothing.</summary>
        public string LeftOut(string suite) => Section(suite).SingleOrDefault(line => line.EndsWith("left out", StringComparison.Ordinal)) ?? "";

        IEnumerable<string> Section(string suite) => Lines.SkipWhile(line => !IsHeadingOf(line, suite)).Skip(1)
            .TakeWhile(line => !line.StartsWith("### ", StringComparison.Ordinal));

        static bool IsHeadingOf(string line, string suite) => line.StartsWith($"### {suite} (", StringComparison.Ordinal);

        public IssueRun(string? openIssues, params Result[] results)
            : this(openIssues, [.. results.Select(Json)])
        {
        }

        public IssueRun(string? openIssues, string[] files, IReadOnlyDictionary<string, string>? extraEnv = null, string[]? args = null,
            string? script = null)
        {
            var folder = TempDir.CreateForProcessLifetime();
            foreach (var (content, index) in files.Select((content, index) => (content, index)))
            {
                var deep = Directory.CreateDirectory(Path.Combine(folder, $"{index:D4}", "artifact", "suite", "source")).FullName;
                File.WriteAllText(Path.Combine(deep, "result.json"), content);
            }

            var bin = ScriptProcess.MakeBinDir("jq");
            ScriptProcess.AddStub(bin, "gh", GhStub);
            var env = new Dictionary<string, string>(extraEnv ?? new Dictionary<string, string>())
            {
                ["MUTATION_STUB_DIR"] = stubDir, ["GH_TOKEN"] = "stub", ["GITHUB_REPOSITORY"] = "GenWave-Org/genwave",
            };
            if (openIssues is not null)
                env["MUTATION_STUB_OPEN_ISSUES"] = openIssues;
            script ??= Path.Combine(MutationHarness.Repo, "tools", "mutation", "mutation_issue.sh");
            (ExitCode, _, StdErr) = ScriptProcess.Run(script, bin, null, env, args ?? [folder]);
        }
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — the issue
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioTheFirstNight
    {
        readonly IssueRun run = new(null, CoreResult("2027-01-04", 80));

        [Fact]
        public void OneLabelledIssueIsCreated() =>
            Assert.Single(run.Calls, call => call.StartsWith("gh issue create", StringComparison.Ordinal) && call.Contains("--label mutation-report", StringComparison.Ordinal));

        [Fact]
        public void TheTitleIsFixed() =>
            Assert.Single(run.Calls, call => call.StartsWith("gh issue create --title Mutation testing report --label", StringComparison.Ordinal));

        [Fact]
        public void TheLabelIsMadeRightBeforeTheIssue() =>
            Assert.Equal(["gh issue list", "gh label create", "gh issue create"],
                run.Calls.Select(call => string.Join(' ', call.Split(' ').Take(3))));

        [Fact]
        public void OnlyOpenIssuesOfTheLabelAreLookedFor() =>
            Assert.Single(run.Calls, call => call.StartsWith("gh issue list --label mutation-report --state open", StringComparison.Ordinal));

        [Fact]
        public void TheRowShowsNoChange() => Assert.Equal("-", run.Cells(Core).Last());

        [Fact]
        public void TheListIsCalledWorthALook() => Assert.Contains("## Caught nothing (worth a look)", run.Lines);

        [Fact]
        public void ItSaysAnUnlistedTestIsNotProvenGood() =>
            Assert.Contains("A test that is not listed isn't proven good", run.Body, StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioALaterNight
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80), CoreResult("2027-01-05", 82.5));

        [Fact]
        public void TheSameIssueIsEdited() => Assert.Single(run.Calls, call => call.StartsWith("gh issue edit 77", StringComparison.Ordinal));

        [Fact]
        public void NoOtherIssueOrCommentIsMade() => Assert.Equal(["gh issue list", "gh issue edit"], run.IssueCalls);

        [Fact]
        public void TheRowShowsTheNewScore() => Assert.Equal("82.5", run.Cells(Core)[3]);

        [Fact]
        public void TheRowShowsTheNewDate() => Assert.Equal("2027-01-05", run.Cells(Core)[2]);

        [Fact]
        public void TheRowShowsTheChange() => Assert.Equal("+2.5", run.Cells(Core)[4]);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAScoreThatFell
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-03", 90), CoreResult("2027-01-04", 80.2),
            CoreResult("2027-01-05", null, finished: false), CoreResult("2027-01-06", 77.1));

        /// <summary>Against the last run that had a score, not the one that didn't finish or an older one.</summary>
        [Fact]
        public void TheChangeIsAgainstTheLastScore() => Assert.Equal("-3.1", run.Cells(Core)[4]);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAFallTooSmallToShow
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80.04), CoreResult("2027-01-05", 80));

        [Fact]
        public void TheChangeIsZero() => Assert.Equal("0", run.Cells(Core)[4]);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioARunWithNothingToScore
    {
        readonly IssueRun latest = new("77", CoreResult("2027-01-04", 80), CoreResult("2027-01-05", null));
        readonly IssueRun between = new("77", CoreResult("2027-01-04", 80), CoreResult("2027-01-05", null), CoreResult("2027-01-06", 77));

        [Fact]
        public void ItsRowSaysSoAndKeepsTheLastScore() =>
            Assert.Equal("nothing to score, last 80 on 2027-01-04", latest.Cells(Core)[3]);

        [Fact]
        public void TheNextChangeSkipsIt() => Assert.Equal("-3", between.Cells(Core)[4]);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioSeveralOpenIssues
    {
        readonly IssueRun run = new("91,12,40", CoreResult("2027-01-04", 80));

        [Fact]
        public void TheOldestIsEdited() => Assert.Single(run.Calls, call => call.StartsWith("gh issue edit 12 ", StringComparison.Ordinal));

        [Fact]
        public void NothingElseIsChanged() => Assert.Equal(["gh issue list", "gh issue edit"], run.IssueCalls);
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — split suites
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioTwoHostSlices
    {
        readonly IssueRun run = new("77",
            HostResult(1, "2027-01-04", caught: [], nothing: ["Feature.CaughtLater", "Feature.NeverCaught"]) with { NotChecked = ["Feature.Unknown"] },
            HostResult(2, "2027-01-05", caught: ["Feature.CaughtLater"], nothing: []));

        [Fact]
        public void TheFirstSliceKeepsItsOwnDate() => Assert.Equal("2027-01-04", run.Cells(Host, $"| 1/{HostSlices} |")[3]);

        [Fact]
        public void TheSecondSliceHasItsOwnDate() => Assert.Equal("2027-01-05", run.Cells(Host, $"| 2/{HostSlices} |")[3]);

        [Fact]
        public void ASliceHasCountsInPlaceOfAScore() =>
            Assert.Equal([Host, "src/GenWave.Host", $"1/{HostSlices}", "2027-01-04", "0", "2", "1"], run.Cells(Host, $"| 1/{HostSlices} |"));

        [Fact]
        public void ATestThatCaughtNothingAnywhereIsListed() => Assert.Equal(["Feature.NeverCaught"], run.Listed(Host));

        [Fact]
        public void ATestThatCaughtSomethingInOneSliceIsNot() => Assert.DoesNotContain("CaughtLater", run.Body, StringComparison.Ordinal);

        [Fact]
        public void SlicesNeverRunHaveNoRow() => Assert.Equal(2, run.Lines.Count(line => line.StartsWith($"| {Host} ", StringComparison.Ordinal)));

        [Fact]
        public void ThePartsWithNoResultAreCountedInOneLine()
        {
            var all = MutationHarness.Pairs().Sum(pair => pair.Slices);

            Assert.Single(run.Lines, line =>
                line == $"No result yet for {all - 2} of {all} parts. A part is a test project with one source, or one slice of a split one.");
        }
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAResultOfAnOldSplit
    {
        readonly IssueRun run = new("77",
            HostResult(1, "2027-01-04", caught: [], nothing: ["Feature.Current"]),
            HostResult(2, "2027-01-04", caught: ["Feature.Current"], nothing: ["Feature.OldSplit"]) with { Slices = 7 },
            CoreResult("2027-01-04", 80, true, "Feature.GonePair") with { Source = "src/GenWave.Gone" });

        [Fact]
        public void ItsSliceHasNoRow() => Assert.Equal("", run.Row("/7 |"));

        [Fact]
        public void ItsVerdictsDoNotCount() => Assert.Equal(["Feature.Current"], run.Listed(Host));

        [Fact]
        public void APairThatIsGoneIsLeftOut() => Assert.DoesNotContain("Gone", run.Body, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — one verdict over every source and date
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioATestCaughtAgainstAnotherSource
    {
        readonly IssueRun run = new("77",
            TtsResult("src/GenWave.Tts", caught: [], nothing: ["Feature.CoreOnly", "Feature.Shared"]),
            TtsResult("src/GenWave.Core", caught: ["Feature.CoreOnly"], nothing: ["Feature.Shared"]),
            CoreCaught("2027-01-04", "Feature.Shared"));

        /// <summary>Once, though two sources saw it. The same name in another test project is another test.</summary>
        [Fact]
        public void OnlyItsOwnTestProjectClearsIt() => Assert.Equal(["Feature.Shared"], run.Listed(Tts));

        [Fact]
        public void AProjectWithNothingToListHasNoHeading() => Assert.Equal("", run.Heading(Core));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioALaterRunOfTheSamePair
    {
        readonly IssueRun run = new("77",
            CoreResult("2027-01-04", 80, true, "Feature.Fixed"), CoreCaught("2027-01-03", "Feature.NowSilent"),
            CoreResult("2027-01-05", 80, true, "Feature.NowSilent"), CoreResult("2027-01-06", null, finished: false));

        [Fact]
        public void OnlyTheLatestFinishedResultCounts() => Assert.Equal(["Feature.NowSilent"], run.Listed(Core));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioARunMadeTwiceOnOneDate
    {
        static readonly Result Done = CoreResult("2027-01-04", 80, true, "Feature.Done");

        readonly IssueRun finishedFirst = new("77", Done, CoreResult("2027-01-04", null, finished: false));
        readonly IssueRun finishedLast = new("77", CoreResult("2027-01-04", null, finished: false), Done);
        readonly IssueRun bothFinished = new("77", Done, CoreResult("2027-01-04", 85, true, "Feature.Second"));

        [Fact]
        public void AFinishedOneWins() => Assert.Equal(["80", "80"], new[] { finishedFirst.Cells(Core)[3], finishedLast.Cells(Core)[3] });

        [Fact]
        public void OfTwoFinishedTheLastByPathWins() => Assert.Equal(["Feature.Second"], bothFinished.Listed(Core));

        [Fact]
        public void ItIsNotAChange() => Assert.Equal("-", bothFinished.Cells(Core)[4]);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioALowScore
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 3));

        [Fact]
        public void ExitsZero() => Assert.Equal(0, run.ExitCode);

        [Fact]
        public void NeverTouchesTheNightlyRedIssue() => Assert.DoesNotContain(run.Calls, call => call.Contains("nightly-red", StringComparison.Ordinal));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAPairThatDidNotFinish
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80), CoreResult("2027-01-05", null, finished: false));

        [Fact]
        public void ItsRowSaysSo() => Assert.Contains("did not finish", run.Row(Core), StringComparison.Ordinal);

        [Fact]
        public void ItsRowKeepsTheLastScoreWithItsDate() => Assert.Equal("did not finish, last 80 on 2027-01-04", run.Cells(Core)[3]);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioASliceThatDidNotFinish
    {
        readonly IssueRun run = new("77",
            HostResult(1, "2027-01-04", caught: ["A", "B", "C"], nothing: ["D"]),
            HostResult(1, "2027-01-11", caught: [], nothing: [], finished: false),
            HostResult(2, "2027-01-11", caught: [], nothing: [], finished: false));

        [Fact]
        public void ItsRowKeepsTheLastCountsWithTheirDate() =>
            Assert.Equal(["2027-01-11, did not finish (counts from 2027-01-04)", "3", "1", "0"], run.Cells($"| 1/{HostSlices} |")[3..]);

        [Fact]
        public void ASliceThatNeverFinishedHasNoCounts() =>
            Assert.Equal(["2027-01-11, did not finish", "-", "-", "-"], run.Cells($"| 2/{HostSlices} |")[3..]);
    }

    /// <summary>Test names come from code, so they may hold anything.</summary>
    [Trait("Category", "Script")]
    public sealed class ScenarioANameThatLooksLikeMarkdown
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80, true, "A.B(x: \"@octocat\n# <img src=x>\r\n| y |\")"));

        [Fact]
        public void ItStaysOnOneIndentedLine() =>
            Assert.Equal("    A.B(x: \"@octocat # <img src=x> | y |\")", Assert.Single(run.Lines, line => line.Contains("octocat", StringComparison.Ordinal)));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioMoreNamesThanAnIssueCanHold
    {
        const int Count = 4000;

        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80, true, Names(Count, "FeatureWithQuiteALongName")));

        [Fact]
        public void TheTextFits() => Assert.InRange(run.Body.Length, 60_000, 65_535);

        [Fact]
        public void ItSaysHowManyWereLeftOut() => Assert.Equal(LeftOutLine(Count - run.Listed(Core).Length), run.LeftOut(Core));

        [Fact]
        public void TheHeadingHasTheTotal() => Assert.Equal($"### {Core} (4000)", run.Heading(Core));

        [Fact]
        public void TheRowIsStillThere() => Assert.NotEqual("", run.Row(Core));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOneProjectWithFarMoreNames
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80, true, Names(1500, "FeatureWithQuiteALongName")),
            TtsResult("src/GenWave.Tts", caught: [], nothing: ["Feature.TheOnlyOne"]));

        [Fact]
        public void TheSmallProjectIsStillListed() => Assert.Equal(["Feature.TheOnlyOne"], run.Listed(Tts));

        [Fact]
        public void TheSmallProjectHasNothingLeftOut() => Assert.Equal("", run.LeftOut(Tts));

        [Fact]
        public void TheBigOneSaysHowManyItLeftOut() => Assert.Equal(LeftOutLine(1500 - run.Listed(Core).Length), run.LeftOut(Core));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTwoProjectsThatDoNotBothFit
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80, true, Names(1000, "First")),
            TtsResult("src/GenWave.Tts", caught: [], nothing: Names(1000, "Again")));

        [Fact]
        public void TheyShareTheSpaceNameForName() => Assert.InRange(run.Listed(Core).Length - run.Listed(Tts).Length, 0, 1);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTooManyNamesOutsideAscii
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80, true, Names(4000, "Fonctionnalité_éàü_測試_🎵")));

        [Fact]
        public void TheTextFitsEvenCountedInBytes() => Assert.InRange(Encoding.UTF8.GetByteCount(run.Body), 55_000, 65_535);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioManyProjectsFullOfNames
    {
        readonly IssueRun run = new("77", [.. MutationHarness.Pairs().SelectMany(pair => Enumerable.Range(1, pair.Slices).Select(slice =>
            new Result(pair.Suite, pair.Source, slice, pair.Slices, "2027-01-04", true, pair.Slices == 1 ? 80 : null, [],
                Names(200, $"{pair.Suite}{pair.Source}{slice}"), [])))]);

        [Fact]
        public void TheTextFits() => Assert.InRange(Encoding.UTF8.GetByteCount(run.Body), 1, 65_535);

        [Fact]
        public void EveryProjectSaysWhatItLeftOut() => Assert.All(MutationHarness.Pairs().Select(pair => pair.Suite).Distinct(),
            suite => Assert.EndsWith(" more names left out", run.LeftOut(suite), StringComparison.Ordinal));

        [Fact]
        public void NoRowIsCut() => Assert.Equal(MutationHarness.Pairs().Sum(pair => pair.Slices),
            run.Lines.Count(line => line.StartsWith("| GenWave.", StringComparison.Ordinal)));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioSomeFilesThatCannotBeRead
    {
        readonly IssueRun run = new("77",
        [
            Json(CoreResult("2027-01-04", 80)),
            "{ broken",
            "",
            Json(CoreResult("2027-01-05", 81)) + Json(CoreResult("2027-01-06", 82)),
            Json(CoreResult("2027-01-07", 83) with { Date = "2027-01-07 | @octocat" }),
            Json(CoreResult("2027-01-08", 84)).Replace("\"score\":84", "\"score\":\"@octocat\"", StringComparison.Ordinal),
        ]);

        [Fact]
        public void TheOthersStillCount() => Assert.Equal("80", run.Cells(Core)[3]);

        [Fact]
        public void TheIssueSaysHowMany() => Assert.Contains("5 result files could not be read.", run.Body, StringComparison.Ordinal);

        [Fact]
        public void EachIsNamed() => Assert.Equal(["0001", "0002", "0003", "0004", "0005"],
            run.StdErr.Split('\n').Where(line => line.Contains("cannot read result", StringComparison.Ordinal))
                .Select(line => line.Split('/')[^5]));

        [Fact]
        public void ExitsZero() => Assert.Equal(0, run.ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOneFileThatCannotBeRead
    {
        readonly IssueRun run = new("77", [Json(CoreResult("2027-01-04", 80)), "{ broken"]);

        [Fact]
        public void TheIssueSaysOneFile() => Assert.Contains("1 result file could not be read.", run.Lines);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheTextCannotBeBuilt
    {
        readonly IssueRun run = new("77", [Json(CoreResult("2027-01-04", 80))], script: ScriptBesideABrokenMap());

        [Fact]
        public void TheScriptFails() => Assert.NotEqual(0, run.ExitCode);

        [Fact]
        public void TheIssueIsNotTouched() => Assert.Empty(run.IssueCalls);

        static string ScriptBesideABrokenMap()
        {
            var folder = TempDir.CreateForProcessLifetime();
            foreach (var name in new[] { "mutation_issue.sh", "mutation_issue.jq", "verdicts.jq" })
                File.Copy(Path.Combine(MutationHarness.Repo, "tools", "mutation", name), Path.Combine(folder, name));
            File.WriteAllText(Path.Combine(folder, "suites.json"), "{ broken");
            return Path.Combine(folder, "mutation_issue.sh");
        }
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioNoReadableResult
    {
        readonly IssueRun none = new("77", Array.Empty<string>());
        readonly IssueRun broken = new("77", ["{ broken"]);

        [Fact]
        public void WithNoFileItExitsOne() => Assert.Equal(1, none.ExitCode);

        [Fact]
        public void WithOnlyBrokenFilesItExitsOne() => Assert.Equal(1, broken.ExitCode);

        [Fact]
        public void TheIssueIsNotTouched() => Assert.Empty(none.Calls.Concat(broken.Calls));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioBadArguments
    {
        [Theory]
        [InlineData()]
        [InlineData("/nowhere/at/all")]
        [InlineData(".", ".")]
        public void ExitsTwo(params string[] args) => Assert.Equal(2, new IssueRun("77", [], args: args).ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioGhFails
    {
        static IssueRun Failing(string call, string? openIssues) =>
            new(openIssues, [Json(CoreResult("2027-01-04", 80))], new Dictionary<string, string> { ["MUTATION_STUB_FAILS"] = call });

        readonly IssueRun list = Failing("issue list", null);

        [Fact]
        public void AFailedListFailsTheScript() => Assert.NotEqual(0, list.ExitCode);

        [Fact]
        public void AFailedListNeverMakesAnIssue() => Assert.Equal(["gh issue list"], list.IssueCalls);

        [Fact]
        public void AFailedCreateFailsTheScript() => Assert.NotEqual(0, Failing("issue create", null).ExitCode);

        [Fact]
        public void AFailedEditFailsTheScript() => Assert.NotEqual(0, Failing("issue edit", "77").ExitCode);

        [Theory]
        [InlineData("")]
        [InlineData("{}")]
        [InlineData("[{}]")]
        [InlineData("""[{"number":null}]""")]
        [InlineData("""[{"number":false}]""")]
        [InlineData("""[{"number":0}]""")]
        [InlineData("""[{"number":1.5}]""")]
        [InlineData("""[{"number":7},{}]""")]
        [InlineData("""[{"number":"--help"}]""")]
        public void AnAnswerThatIsNoListNeverMakesAnIssue(string answer)
        {
            var run = new IssueRun(null, [Json(CoreResult("2027-01-04", 80))], new Dictionary<string, string> { ["MUTATION_STUB_LIST_ANSWER"] = answer });

            Assert.NotEqual(0, run.ExitCode);
            Assert.Equal(["gh issue list"], run.IssueCalls);
        }
    }
}
