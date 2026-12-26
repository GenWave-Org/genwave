// STORY-593 — One issue with the current picture (SPEC F223.17, F223.18 · PLAN T851, T852)
//
// BDD specification — xUnit. Drives tools/mutation/mutation_issue.sh and fetch_results.sh with a scripted
// `gh`, and pins the issue job of .github/workflows/mutation.yml.
// Contract: `mutation_issue.sh <results dir>` reads every result.json below the folder, old and new:
// {suite, source, slice, slices, date, finished, score, caught, nothing, notChecked}.
// The slice counts come from the real tools/mutation/suites.json. The run on GitHub (AC7) is made by hand.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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

    // ---------------------------------------------------------------------
    // Fetching the results of recent runs (PLAN T852)
    // ---------------------------------------------------------------------

    const long ThisRun = 9000;

    sealed record Artifact(string Name, int Minute = 0, bool Expired = false);

    sealed record WorkflowRun(long Id, string Event, params Artifact[] Artifacts);

    /// <summary>
    /// Answers the two lists from files and, like gh, gives only the first page without --paginate, fails a
    /// download that matches nothing, and gives each artifact a folder of its own. MUTATION_STUB_FAILS names
    /// the start of one call that fails; MUTATION_STUB_CUT_OFF a part of one list that fails after page one.
    /// </summary>
    const string FetchStub = """
        printf 'gh %s\n' "$*" >> "$MUTATION_STUB_DIR/gh.log"
        if [ -n "${MUTATION_STUB_FAILS:-}" ]; then case "$*" in "$MUTATION_STUB_FAILS"*) exit 4 ;; esac; fi
        answer() {
          if [ -n "${MUTATION_STUB_CUT_OFF:-}" ]; then
            case "$2" in *"$MUTATION_STUB_CUT_OFF"*) cat "$MUTATION_STUB_DIR/$1.1"; exit 4 ;; esac
          fi
          case " $2 " in *" --paginate "*) cat "$MUTATION_STUB_DIR/$1".* ;; *) cat "$MUTATION_STUB_DIR/$1.1" ;; esac
        }
        case "$1" in
          api)
            case "$*" in
              *workflows/mutation.yml/runs*) answer runs "$*" ;;
              *) all="$*"; id=${all#*actions/runs/}; answer "artifacts-${id%%/*}" "$all" ;;
            esac ;;
          run)
            id=$3; shift 3
            while [ $# -gt 0 ]; do
              case "$1" in --pattern) pattern=$2 ;; --dir) dir=$2 ;; esac
              shift
            done
            found=
            for name in $(cat "$MUTATION_STUB_DIR/artifacts-$id".* | jq -r '.artifacts[] | select(.expired | not) | .name'); do
              case "$name" in $pattern) ;; *) continue ;; esac
              found=1
              mkdir -p "$dir/$name/suite/source"
              cp "$MUTATION_STUB_DIR/result-$id.json" "$dir/$name/suite/source/result.json"
            done
            [ -n "$found" ] || { echo 'no artifact matches any of the names or patterns provided' >&2; exit 1; } ;;
        esac
        """;

    /// <summary>One run of fetch_results.sh as run <see cref="ThisRun"/> on the branch "main".</summary>
    sealed class Fetch
    {
        readonly string stubDir = TempDir.CreateForProcessLifetime();

        public string Folder { get; } = Path.Combine(TempDir.CreateForProcessLifetime(), "results");
        public int ExitCode { get; }
        public string[] Calls => File.Exists(Path.Combine(stubDir, "gh.log")) ? File.ReadAllLines(Path.Combine(stubDir, "gh.log")) : [];
        public string[] Downloads => [.. Calls.Where(call => call.StartsWith("gh run download ", StringComparison.Ordinal))];

        /// <summary>Each download as "run pattern", in the order they were made.</summary>
        public string[] Fetched => [.. Downloads.Select(call => call.Split(' ')).Select(words => $"{words[3]} {words[Array.IndexOf(words, "--pattern") + 1]}")];

        public string[] Files => Directory.Exists(Folder)
            ? [.. Directory.GetFiles(Folder, "result.json", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Folder, file)).Order(StringComparer.Ordinal)]
            : [];

        /// <param name="thisRun">The artifacts of the run that is fetching.</param>
        /// <param name="pages">The pages of the list of runs, newest first as GitHub gives them.</param>
        public Fetch(Artifact[] thisRun, WorkflowRun[][] pages, string? fails = null, IReadOnlyDictionary<string, string>? env = null,
            string[]? args = null, string? runsAnswer = null, int artifactPageSize = 100)
        {
            var runNumber = 0;
            foreach (var page in pages)
                Write($"runs.{++runNumber}", runsAnswer ?? JsonSerializer.Serialize(new
                {
                    workflow_runs = page.Select(run => new Dictionary<string, object> { ["id"] = run.Id, ["event"] = run.Event }),
                }));
            foreach (var run in pages.SelectMany(page => page).Where(run => run.Id != ThisRun).Append(new WorkflowRun(ThisRun, "schedule", thisRun)))
            {
                var chunks = run.Artifacts.Chunk(artifactPageSize).DefaultIfEmpty([]).ToList();
                for (var page = 0; page < chunks.Count; page++)
                    Write($"artifacts-{run.Id}.{page + 1}", JsonSerializer.Serialize(new
                    {
                        artifacts = chunks[page].Select(artifact => new
                        {
                            name = artifact.Name,
                            expired = artifact.Expired,
                            created_at = $"2027-01-04T06:{artifact.Minute:D2}:00Z",
                        }),
                    }));
                Write($"result-{run.Id}.json", Json(CoreResult("2027-01-04", run.Id == ThisRun ? 90 : 10)));
            }

            var bin = ScriptProcess.MakeBinDir("jq", "mkdir", "cp");
            ScriptProcess.AddStub(bin, "gh", FetchStub);
            var variables = new Dictionary<string, string>
            {
                ["MUTATION_STUB_DIR"] = stubDir, ["GITHUB_REPOSITORY"] = "GenWave-Org/genwave", ["GITHUB_REF_NAME"] = "main",
                ["GITHUB_RUN_ID"] = ThisRun.ToString(CultureInfo.InvariantCulture),
            };
            foreach (var (name, value) in env ?? new Dictionary<string, string>())
                variables[name] = value;
            if (fails is not null)
                variables["MUTATION_STUB_FAILS"] = fails;
            (ExitCode, _, _) = ScriptProcess.Run(Path.Combine(MutationHarness.Repo, "tools", "mutation", "fetch_results.sh"),
                bin, null, variables, args ?? [Folder]);
        }

        void Write(string name, string content) => File.WriteAllText(Path.Combine(stubDir, name), content);
    }

    static Artifact ResultArtifact(int index = 0, int minute = 0, bool expired = false) =>
        new($"mutation-result-{Core}-{index}", minute, expired);

    static Artifact Joined(int minute, bool expired = false) => new("mutation-joined", minute, expired);

    static string RunFolder(long id) => id.ToString("D20", CultureInfo.InvariantCulture);

    [Trait("Category", "Script")]
    public sealed class ScenarioTheRunsToRead
    {
        readonly Fetch fetch = new([ResultArtifact()], [[
            new(ThisRun, "schedule"),
            new(8000, "pull_request", ResultArtifact()),
            new(7000, "schedule", ResultArtifact()),
            new(6000, "workflow_dispatch", ResultArtifact()),
            new(5000, "push", ResultArtifact()),
        ]]);

        [Fact]
        public void OnlyScheduledRunsStartsByHandAndThisRunAreRead() => Assert.Equal(
            ["7000 mutation-result-*", "6000 mutation-result-*", "9000 mutation-result-*"], fetch.Fetched);

        [Fact]
        public void APullRequestsRunIsNotEvenAskedForItsFiles() =>
            Assert.DoesNotContain(fetch.Calls, call => call.Contains("runs/8000/", StringComparison.Ordinal));

        [Fact]
        public void ThisRunIsFetchedOnce() => Assert.Single(fetch.Downloads, call => call.StartsWith("gh run download 9000 ", StringComparison.Ordinal));

        [Fact]
        public void EachRunHasAFolderOfItsOwn() => Assert.Equal(
            new[] { 6000L, 7000, ThisRun }.Select(id => $"{RunFolder(id)}/mutation-result-{Core}-0/suite/source/result.json"), fetch.Files);

        [Fact]
        public void NamesTheRepository() => Assert.All(fetch.Downloads,
            call => Assert.Contains(" --repo GenWave-Org/genwave ", call, StringComparison.Ordinal));

        /// <summary>The day may change while the script runs, so either date is right.</summary>
        [Fact]
        public void AsksForTheRunsOfThisBranchInTheLast30Days()
        {
            var call = Assert.Single(fetch.Calls, call => call.Contains("workflows/mutation.yml/runs", StringComparison.Ordinal));
            var today = DateTime.UtcNow;

            Assert.Contains("-f branch=main ", call, StringComparison.Ordinal);
            Assert.Contains(new[] { 30, 31 }, days =>
                call.Contains($"-f created=>={today.AddDays(-days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} ", StringComparison.Ordinal));
        }

        [Fact]
        public void ExitsZero() => Assert.Equal(0, fetch.ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioListsOfMoreThanOnePage
    {
        readonly Fetch fetch = new([ResultArtifact()], [[new(7000, "schedule", new Artifact("mutation-reports"), ResultArtifact(1))], [new(6000, "schedule", ResultArtifact())]],
            artifactPageSize: 1);

        [Fact]
        public void EveryPageOfRunsAndArtifactsIsRead() => Assert.Equal(
            ["7000 mutation-result-*", "6000 mutation-result-*", "9000 mutation-result-*"], fetch.Fetched);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioRunsWithNothingToRead
    {
        readonly Fetch fetch = new([], [[
            new(7000, "workflow_dispatch", new Artifact("mutation-reports")),
            new(6000, "schedule", ResultArtifact(expired: true), Joined(5, expired: true)),
            new(5000, "schedule"),
        ]]);

        [Fact]
        public void NothingIsDownloaded() => Assert.Empty(fetch.Downloads);

        [Fact]
        public void ExitsZero() => Assert.Equal(0, fetch.ExitCode);

        [Fact]
        public void TheFolderIsThereForTheNextStep() => Assert.True(Directory.Exists(fetch.Folder));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAJoinedArtifact
    {
        readonly Fetch fetch = new([ResultArtifact(minute: 1), Joined(5)], [[
            new(7000, "schedule", ResultArtifact(minute: 1), Joined(5)),
            new(6000, "schedule", ResultArtifact(minute: 9), Joined(5)),
            new(5000, "schedule", ResultArtifact(expired: true), Joined(5)),
            new(4000, "schedule", ResultArtifact(minute: 1), Joined(5, expired: true)),
            new(3000, "schedule", Joined(9), ResultArtifact(1, minute: 5), Joined(3), ResultArtifact(minute: 1)),
        ]]);

        [Fact]
        public void IsReadInPlaceOfTheResultsItHolds() => Assert.Contains("7000 mutation-joined", fetch.Fetched);

        /// <summary>A job run again after the join attaches a result the joined file doesn't hold.</summary>
        [Fact]
        public void IsPassedOverForAResultNewerThanIt() => Assert.Contains("6000 mutation-result-*", fetch.Fetched);

        [Fact]
        public void IsReadWhenTheResultsHaveExpired() => Assert.Contains("5000 mutation-joined", fetch.Fetched);

        [Fact]
        public void IsNotReadOnceItHasExpired() => Assert.Contains("4000 mutation-result-*", fetch.Fetched);

        /// <summary>GitHub lists the newest first: the join made after the job ran again holds everything.</summary>
        [Fact]
        public void IsTheNewestOfSeveral() => Assert.Contains("3000 mutation-joined", fetch.Fetched);

        /// <summary>One left by an earlier attempt, which the upload after this fetch replaces.</summary>
        [Fact]
        public void OfThisRunIsNeverRead() => Assert.Contains("9000 mutation-result-*", fetch.Fetched);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheFetchedResultsBecomeTheIssue
    {
        readonly Fetch fetch = new([ResultArtifact()], [[new(12000, "pull_request", ResultArtifact()), new(800, "schedule", ResultArtifact())]]);

        /// <summary>Same pair and date: run 800 sorts after 9000 by its bare id, but not by its folder.</summary>
        [Fact]
        public void TheLaterRunWins() => Assert.Equal("90",
            new IssueRun("77", [.. fetch.Files.Select(file => File.ReadAllText(Path.Combine(fetch.Folder, file)))]).Cells(Core)[3]);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAFetchThatFails
    {
        static Fetch Failing(string call) => new([ResultArtifact()], [[new(7000, "schedule", ResultArtifact())]], fails: call);

        [Theory]
        [InlineData("api -X GET repos/GenWave-Org/genwave/actions/workflows/")]
        [InlineData("api --paginate repos/GenWave-Org/genwave/actions/runs/7000/")]
        [InlineData("api --paginate repos/GenWave-Org/genwave/actions/runs/9000/")]
        [InlineData("run download 7000 ")]
        [InlineData("run download 9000 ")]
        public void FailsTheScript(string call) => Assert.NotEqual(0, Failing(call).ExitCode);

        /// <summary>What did arrive reads as a complete, shorter list.</summary>
        [Theory]
        [InlineData("workflows/mutation.yml/runs")]
        [InlineData("actions/runs/7000/artifacts")]
        public void AListCutOffAfterItsFirstPageFailsBeforeAnyDownload(string list)
        {
            var fetch = new Fetch([ResultArtifact()], [[new(7000, "schedule", ResultArtifact())], [new(6000, "schedule", ResultArtifact())]],
                env: new Dictionary<string, string> { ["MUTATION_STUB_CUT_OFF"] = list });

            Assert.NotEqual(0, fetch.ExitCode);
            Assert.Empty(fetch.Downloads);
        }

        [Theory]
        [InlineData("")]
        [InlineData("{}")]
        [InlineData("""{"workflow_runs":[{"id":"--help","event":"schedule"}]}""")]
        public void AnAnswerThatIsNoListOfRunsFailsTheScript(string answer)
        {
            var fetch = new Fetch([ResultArtifact()], [[]], runsAnswer: answer);

            Assert.NotEqual(0, fetch.ExitCode);
            Assert.Empty(fetch.Downloads);
        }
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioFetchingWithBadArguments
    {
        [Theory]
        [InlineData("GITHUB_REPOSITORY", "")]
        [InlineData("GITHUB_REF_NAME", "")]
        [InlineData("GITHUB_RUN_ID", "")]
        [InlineData("GITHUB_RUN_ID", "12x")]
        public void WithoutItsVariablesItExitsTwo(string name, string value)
        {
            var fetch = new Fetch([], [[]], env: new Dictionary<string, string> { [name] = value });

            Assert.Equal(2, fetch.ExitCode);
            Assert.Empty(fetch.Calls);
        }

        [Theory]
        [InlineData()]
        [InlineData("")]
        [InlineData("a", "b")]
        public void WithoutOneFolderItExitsTwo(params string[] args) => Assert.Equal(2, new Fetch([], [[]], args: args).ExitCode);
    }

    // ---------------------------------------------------------------------
    // The issue job (PLAN T852)
    // ---------------------------------------------------------------------

    static string IssueJob => MutationWorkflow.Job("issue");

    static string Step(string name) => Regex.Match(IssueJob, $@"(?m)^      - name: {name}\n(?:        .*(?:\n|\z))+").Value;

    [Trait("Category", "Script")]
    public sealed class ScenarioTheIssueJob
    {
        [Fact]
        public void RunsAfterTheNightlyRuns() => Assert.Matches(@"(?m)^    needs: nightly$", IssueJob);

        /// <summary>After a failed job too; never for a pull request, one suite, a failed plan or a cancelled run.</summary>
        [Fact]
        public void RunsWheneverTheNightlyRunsDid() => Assert.Matches(
            @"(?m)^    if: \$\{\{ !cancelled\(\) && needs\.nightly\.result != 'skipped' \}\}$", IssueJob);

        [Fact]
        public void MayWriteIssuesAndReadTheRest() => Assert.Matches(
            @"(?m)^    permissions:\n      contents: read\n      actions: read\n      issues: write\n(?!      )", IssueJob);

        [Fact]
        public void IsTheOnlyPlaceThatMayWrite() => Assert.Equal(["issues: write"],
            Regex.Matches(MutationWorkflow.Text, @"[\w-]+: write(-all)?|write-all").Select(match => match.Value));

        [Fact]
        public void WritesOneAtATimeAndIsNeverCancelledForIt() => Assert.Matches(
            @"(?m)^    concurrency:\n      group: mutation-issue\n      cancel-in-progress: false$", IssueJob);

        [Fact]
        public void EndsWithinAQuarterHour() => Assert.Matches(@"(?m)^    timeout-minutes: 15$", IssueJob);

        [Fact]
        public void ChecksOutWithoutKeepingTheToken() => Assert.Matches(
            @"(?m)^      - uses: actions/checkout@v7\n        with:\n          persist-credentials: false$", IssueJob);

        [Fact]
        public void FetchesThenKeepsThenWrites() => Assert.Equal(
            ["uses: actions/checkout@v7", "name: Fetch the recent results", "name: Keep this run's results together", "name: Write the issue"],
            Regex.Matches(IssueJob, @"(?m)^      - (.*)$").Select(match => match.Groups[1].Value));

        [Theory]
        [InlineData("Fetch the recent results", "fetch_results.sh")]
        [InlineData("Write the issue", "mutation_issue.sh")]
        public void EachScriptGetsTheTokenAndTheSameFolder(string step, string script)
        {
            Assert.Matches(@"(?m)^        env:\n          GH_TOKEN: \$\{\{ github\.token \}\}$", Step(step));
            Assert.Matches($@"(?m)^        run: tools/mutation/{Regex.Escape(script)} ""\$RUNNER_TEMP/results""$", Step(step));
        }

        /// <summary>A step condition could keep half a fetch, or write the issue from it.</summary>
        [Fact]
        public void NoStepRunsAfterAFailure() => Assert.DoesNotMatch(@"(?m)^        if:", IssueJob);

        [Fact]
        public void KeepsThisRunsFolderUnderTheNameTheScriptReads()
        {
            var step = Step("Keep this run's results together");

            Assert.Matches(@"(?m)^        uses: actions/upload-artifact@v7$", step);
            Assert.Matches(@"(?m)^          name: mutation-joined$", step);
            Assert.Matches(@"(?m)^          path: \$\{\{ runner\.temp \}\}/results/\*\$\{\{ github\.run_id \}\}/\*\*/result\.json$", step);
            Assert.Matches(@"(?m)^          overwrite: true$", step);
            Assert.Matches(@"(?m)^          retention-days: 30$", step);
            Assert.Matches(@"(?m)^          if-no-files-found: ignore$", step);
        }

        [Theory]
        [InlineData("fetch_results.sh")]
        [InlineData("mutation_issue.sh")]
        public void CanRunItsScripts(string script)
        {
            // Always so here; the check is what lets the platform analyzer accept the call below.
            if (!OperatingSystem.IsWindows())
                Assert.True(File.GetUnixFileMode(Path.Combine(MutationHarness.Repo, "tools", "mutation", script))
                    .HasFlag(UnixFileMode.UserExecute));
        }
    }
}
