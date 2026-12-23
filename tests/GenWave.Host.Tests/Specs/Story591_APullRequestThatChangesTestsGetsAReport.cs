// STORY-591 — A PR that changes tests gets a report (SPEC F223.10–.14 · PLAN T845/T848)
//
// BDD specification — xUnit. AC1, AC2 and the sad paths drive `run.sh --changed` with a scripted `git`
// and `dotnet`; AC3–AC5 are text pins over .github/workflows/mutation.yml. The real PR (AC6) is T849.

using System.Text.RegularExpressions;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureAPullRequestThatChangesTestsGetsAReport
{
    const string PendingRunner = "pending: T845";
    const string PendingWorkflow = "pending: T848";

    static string WorkflowFile(string name) => File.ReadAllText(Path.Combine(MutationHarness.Repo, ".github", "workflows", name));
    static string Workflow => WorkflowFile("mutation.yml");

    static string Job(string name)
    {
        var match = Regex.Match(Workflow, $@"^  {Regex.Escape(name)}:\n(.*?)(?=^  [a-z-]+:\n|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value : throw new InvalidOperationException($"mutation.yml has no job named {name}");
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — the runner
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioOneTalkRulesSpecFileChanged
    {
        readonly MutationHarness harness = new()
        {
            ChangedFiles = "tests/GenWave.TalkRules.Tests/Specs/Story569_ChatAndAdRulesMoved.cs\nsrc/GenWave.TalkRules/ReadMe.md\n",
        };

        public ScenarioOneTalkRulesSpecFileChanged() => harness.Run("--changed", "--base", "0123456789abcdef0123456789abcdef01234567");

        [Fact(Skip = PendingRunner)]
        public void OnlyTalkRulesPairsRun() =>
            Assert.Equal(MutationHarness.Pairs().Count(pair => pair.Suite == "GenWave.TalkRules.Tests"), harness.Configs().Count);

        [Fact(Skip = PendingRunner)]
        public void TheFilterNamesTheFilesClass() =>
            Assert.Contains("FeatureChatAndAdRulesMoved", harness.Configs()[0].GetProperty("test-case-filter").GetString(), StringComparison.Ordinal);

        [Fact(Skip = PendingRunner)]
        public void OnlyChangesSinceTheBaseAreBroken() =>
            Assert.Equal("0123456789abcdef0123456789abcdef01234567", harness.Configs()[0].GetProperty("since").GetProperty("target").GetString());

        [Fact(Skip = PendingRunner)]
        public void TheSummaryNamesTheTestThatCaughtNothing() => Assert.Contains("CatchesNothing", harness.Summary(), StringComparison.Ordinal);

        [Fact(Skip = PendingRunner)]
        public void TheSummaryNamesTheTestThatWasNotChecked() => Assert.Contains("NeverReached", harness.Summary(), StringComparison.Ordinal);

        [Fact(Skip = PendingRunner)]
        public void TheSummaryCountsTheTestsThatCaughtSomething() =>
            Assert.Matches(@"(?i)caught something\D*1\b", harness.Summary());

        [Fact(Skip = PendingRunner)]
        public void TheSummaryCountsTheTestsThatCaughtNothing() =>
            Assert.Matches(@"(?i)caught nothing\D*1\b", harness.Summary());

        [Fact(Skip = PendingRunner)]
        public void TheSummaryCountsTheTestsNotChecked() =>
            Assert.Matches(@"(?i)not checked\D*1\b", harness.Summary());
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — the workflow
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioItsOwnWorkflow
    {
        [Fact(Skip = PendingWorkflow)]
        public void RunsOnPullRequests() => Assert.Matches(@"(?m)^  pull_request:", Workflow);

        [Fact(Skip = PendingWorkflow)]
        public void ThePrJobCallsTheRunner() => Assert.Contains("tools/mutation/run.sh --changed", Job("pr"), StringComparison.Ordinal);

        [Fact(Skip = PendingWorkflow)]
        public void ThePrJobWritesTheJobSummary() => Assert.Contains("GITHUB_STEP_SUMMARY", Job("pr"), StringComparison.Ordinal);

        [Fact(Skip = PendingWorkflow)]
        public void CiDoesNotStartStryker() => Assert.DoesNotContain("tools/mutation", WorkflowFile("ci.yml"), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioSafeForForks
    {
        [Fact(Skip = PendingWorkflow)]
        public void TheWorkflowOnlyReadsByDefault() => Assert.Matches(@"(?m)^permissions:\n  contents: read\n(?!  )", Workflow);

        [Fact(Skip = PendingWorkflow)]
        public void ThePrJobAsksForNoMore() => Assert.DoesNotContain("permissions:", Job("pr"), StringComparison.Ordinal);

        [Fact(Skip = PendingWorkflow)]
        public void ThePrJobUsesNoSecrets() => Assert.DoesNotContain("secrets.", Job("pr"), StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioStartedByHand
    {
        static string Inputs => Regex.Match(Workflow, @"(?ms)^  workflow_dispatch:\n(.*?)(?=^\S|^  \S)").Groups[1].Value;

        [Theory(Skip = PendingWorkflow)]
        [InlineData("suite")]
        [InlineData("source")]
        [InlineData("slice")]
        public void TakesTheInput(string name) => Assert.Matches($@"(?m)^      {name}:", Inputs);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioNoTestClassChanged
    {
        readonly MutationHarness harness = new() { ChangedFiles = "README.md\nsrc/GenWave.Core/Sample.cs\n" };
        readonly int exitCode;

        public ScenarioNoTestClassChanged() => exitCode = harness.Run("--changed").ExitCode;

        [Fact(Skip = PendingRunner)]
        public void ExitsZero() => Assert.Equal(0, exitCode);

        [Fact(Skip = PendingRunner)]
        public void TheSummarySaysThereWasNothingToCheck() => Assert.Contains("nothing to check", harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact(Skip = PendingRunner)]
        public void StrykerDoesNotStart() => Assert.Empty(harness.Configs());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioOnlyScriptTestsChanged
    {
        readonly MutationHarness harness = new() { ChangedFiles = "tests/GenWave.Host.Tests/Specs/Story589_AVerdictForEveryTest.cs\n" };

        public ScenarioOnlyScriptTestsChanged() => harness.Run("--changed");

        [Fact(Skip = PendingRunner)]
        public void TheSummarySaysThereWasNothingToCheck() => Assert.Contains("nothing to check", harness.Summary(), StringComparison.OrdinalIgnoreCase);

        [Fact(Skip = PendingRunner)]
        public void StrykerDoesNotStart() => Assert.Empty(harness.Configs());
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioATestThatCatchesNothing
    {
        readonly int exitCode = new MutationHarness
        {
            ChangedFiles = "tests/GenWave.TalkRules.Tests/Specs/Story569_ChatAndAdRulesMoved.cs\n",
        }.Run("--changed").ExitCode;

        [Fact(Skip = PendingRunner)]
        public void DoesNotFailTheJob() => Assert.Equal(0, exitCode);
    }
}
