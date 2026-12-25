// STORY-593 — One issue with the current picture (SPEC F223.17, F223.18 · PLAN T851)
//
// BDD specification — xUnit. Drives tools/mutation/mutation_issue.sh with a scripted `gh`.
// Contract: `mutation_issue.sh <results dir>` reads every result.json below the folder, old and new:
// {suite, source, slice, slices, date, finished, score, caught, nothing}. The run on GitHub (AC7) is T852.

using System.Text.Json;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureOneIssueWithTheCurrentPicture
{
    const string Pending = "pending: T851";
    const string Host = "GenWave.Host.Tests";
    const string Core = "GenWave.Core.Tests";

    sealed record Result(string Suite, string Source, int Slice, int Slices, string Date, bool Finished, double? Score, string[] Caught, string[] Nothing);

    static Result CoreResult(string date, double? score, bool finished = true, params string[] nothing) =>
        new(Core, "src/GenWave.Core", 1, 1, date, finished, score, [], nothing);

    static Result HostResult(int slice, string date, string[] caught, string[] nothing) =>
        new(Host, "src/GenWave.Host", slice, 7, date, true, 60 + slice, caught, nothing);

    /// <summary>Keeps the text of the last body it was given; everything else is only logged.</summary>
    const string GhStub = """
        printf 'gh %s\n' "$*" >> "$MUTATION_STUB_DIR/gh.log"
        case "$*" in
          "issue list"*)
            if [ -n "${MUTATION_STUB_OPEN_ISSUE:-}" ]; then echo "[{\"number\":${MUTATION_STUB_OPEN_ISSUE}}]"; else echo "[]"; fi ;;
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

    sealed class IssueRun
    {
        readonly string stubDir = TempDir.CreateForProcessLifetime();

        public int ExitCode { get; }
        public string[] Calls => File.Exists(Path.Combine(stubDir, "gh.log")) ? File.ReadAllLines(Path.Combine(stubDir, "gh.log")) : [];
        public string Body => File.Exists(Path.Combine(stubDir, "body.md")) ? File.ReadAllText(Path.Combine(stubDir, "body.md")) : "";
        public string Row(params string[] parts) =>
            Body.Split('\n').FirstOrDefault(line => line.StartsWith('|') && parts.All(part => line.Contains(part, StringComparison.Ordinal))) ?? "";

        public IssueRun(string? openIssue, params Result[] results)
        {
            var folder = TempDir.CreateForProcessLifetime();
            foreach (var (result, index) in results.Select((result, index) => (result, index)))
            {
                var run = Directory.CreateDirectory(Path.Combine(folder, $"run-{index}")).FullName;
                File.WriteAllText(Path.Combine(run, "result.json"), JsonSerializer.Serialize(result, JsonSerializerOptions.Web));
            }

            var bin = ScriptProcess.MakeBinDir("jq");
            ScriptProcess.AddStub(bin, "gh", GhStub);
            var env = new Dictionary<string, string> { ["MUTATION_STUB_DIR"] = stubDir, ["GH_TOKEN"] = "stub", ["GITHUB_REPOSITORY"] = "GenWave-Org/genwave" };
            if (openIssue is not null)
                env["MUTATION_STUB_OPEN_ISSUE"] = openIssue;
            ExitCode = ScriptProcess.Run(Path.Combine(MutationHarness.Repo, "tools", "mutation", "mutation_issue.sh"), bin, null, env, folder).ExitCode;
        }
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioTheFirstNight
    {
        readonly IssueRun run = new(null, CoreResult("2027-01-04", 80));

        [Fact(Skip = Pending)]
        public void OneLabelledIssueIsCreated() =>
            Assert.Single(run.Calls, call => call.StartsWith("gh issue create", StringComparison.Ordinal) && call.Contains("mutation-report", StringComparison.Ordinal));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioALaterNight
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80), CoreResult("2027-01-05", 82.5));

        [Fact(Skip = Pending)]
        public void TheSameIssueIsEdited() => Assert.Single(run.Calls, call => call.StartsWith("gh issue edit 77", StringComparison.Ordinal));

        [Fact(Skip = Pending)]
        public void NoOtherIssueOrCommentIsMade() =>
            Assert.Equal(["gh issue list", "gh issue edit"], run.Calls.Where(call => call.StartsWith("gh issue", StringComparison.Ordinal))
                .Select(call => string.Join(' ', call.Split(' ').Take(3))));

        [Fact(Skip = Pending)]
        public void TheRowShowsTheNewScore() => Assert.Contains("82.5", run.Row(Core), StringComparison.Ordinal);

        [Fact(Skip = Pending)]
        public void TheRowShowsTheNewDate() => Assert.Contains("2027-01-05", run.Row(Core), StringComparison.Ordinal);

        [Fact(Skip = Pending)]
        public void TheRowShowsTheChange() => Assert.Contains("+2.5", run.Row(Core), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTwoHostSlices
    {
        readonly IssueRun run = new("77",
            HostResult(1, "2027-01-04", caught: [], nothing: ["Feature.CaughtLater", "Feature.NeverCaught"]),
            HostResult(2, "2027-01-05", caught: ["Feature.CaughtLater"], nothing: []));

        [Fact(Skip = Pending)]
        public void TheFirstSliceKeepsItsOwnDate() => Assert.NotEqual("", run.Row(Host, "1/7", "2027-01-04"));

        [Fact(Skip = Pending)]
        public void TheSecondSliceHasItsOwnDate() => Assert.NotEqual("", run.Row(Host, "2/7", "2027-01-05"));

        [Fact(Skip = Pending)]
        public void ATestThatCaughtNothingAnywhereIsListed() => Assert.Contains("NeverCaught", run.Body, StringComparison.Ordinal);

        [Fact(Skip = Pending)]
        public void ATestThatCaughtSomethingInOneSliceIsNot() => Assert.DoesNotContain("CaughtLater", run.Body, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioALowScore
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 3));

        [Fact(Skip = Pending)]
        public void ExitsZero() => Assert.Equal(0, run.ExitCode);

        [Fact(Skip = Pending)]
        public void NeverTouchesTheNightlyRedIssue() => Assert.DoesNotContain(run.Calls, call => call.Contains("nightly-red", StringComparison.Ordinal));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAPairThatDidNotFinish
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80), CoreResult("2027-01-05", null, finished: false));

        [Fact(Skip = Pending)]
        public void ItsRowSaysSo() => Assert.Contains("did not finish", run.Row(Core), StringComparison.OrdinalIgnoreCase);

        [Fact(Skip = Pending)]
        public void ItsRowKeepsTheLastScore() => Assert.Contains("80", run.Row(Core), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioMoreNamesThanAnIssueCanHold
    {
        readonly IssueRun run = new("77", CoreResult("2027-01-04", 80, true,
            [.. Enumerable.Range(1, 2000).Select(n => $"GenWave.Core.Tests.Specs.FeatureWithQuiteALongName+ScenarioNumber{n}.CatchesNothing")]));

        [Fact(Skip = Pending)]
        public void TheTextFits() => Assert.InRange(run.Body.Length, 1, 65_535);

        [Fact(Skip = Pending)]
        public void ItSaysHowManyWereLeftOut() => Assert.Matches(@"\d+ more", run.Body);
    }
}
