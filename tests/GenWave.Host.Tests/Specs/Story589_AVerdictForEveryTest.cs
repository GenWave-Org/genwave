// STORY-589 — A verdict for every test (SPEC F223.7–.9, F223.12 · PLAN T844)
//
// BDD specification — xUnit. Drives tools/mutation/verdicts.sh over small reports in Stryker's own shape.
// Contract: `verdicts.sh [--markdown] <report.json>...` prints {caught, nothing, notChecked, survivors}.

using System.Text.Json;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureAVerdictForEveryTest
{
    const string Pending = "pending: T844";
    const string One = "S.FeatureSample+ScenarioOne.First";
    const string Sibling = "S.FeatureSample+ScenarioOne.Second";
    const string Other = "S.FeatureSample+ScenarioTwo.Third";

    static (int ExitCode, string StdOut, string StdErr) Run(params string[] args) =>
        ScriptProcess.Run(Path.Combine(RepoRootLocator.Find(AppContext.BaseDirectory), "tools", "mutation", "verdicts.sh"),
            ScriptProcess.MakeBinDir("jq"), null, null, args);

    static IReadOnlyList<string> Verdict(string stdOut, string verdict)
    {
        using var document = JsonDocument.Parse(stdOut);
        return document.RootElement.GetProperty(verdict).EnumerateArray().Select(test => test.GetString() ?? "").ToList();
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioOneTestOfEachKind
    {
        readonly string json;
        readonly string markdown;

        public ScenarioOneTestOfEachKind()
        {
            var report = new MutationReport().Test("a", One).Test("b", Sibling).Test("c", Other)
                .Mutant("Killed", ["a"], "a").Mutant("Survived", ["b"]).Mutant("CompileError", ["c"]).Save();
            json = Run(report).StdOut;
            markdown = Run("--markdown", report).StdOut;
        }

        [Fact(Skip = Pending)]
        public void TheOneThatCaughtAMutantCaughtSomething() => Assert.Equal([One], Verdict(json, "caught"));

        [Fact(Skip = Pending)]
        public void TheOneThatOnlyReachedASurvivorCaughtNothing() => Assert.Equal([Sibling], Verdict(json, "nothing"));

        [Fact(Skip = Pending)]
        public void TheOneNoTestedMutantReachedIsNotChecked() => Assert.Equal([Other], Verdict(json, "notChecked"));

        [Fact(Skip = Pending)]
        public void TheSummarySaysWorthALook() => Assert.Contains("worth a look", markdown, StringComparison.OrdinalIgnoreCase);

        [Fact(Skip = Pending)]
        public void TheSummaryNamesTheTestThatCaughtNothing() => Assert.Contains("ScenarioOne.Second", markdown, StringComparison.Ordinal);

        [Fact(Skip = Pending)]
        public void TheSurvivorIsListedWithItsFileAndLine() => Assert.Contains("Sample.cs:42", markdown, StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTwoReports
    {
        readonly string json;

        public ScenarioTwoReports()
        {
            var nothing = new MutationReport().Test("a", One).Mutant("Survived", ["a"]).Save();
            var something = new MutationReport().Test("z", One).Mutant("Killed", ["z"], "z").Save();
            json = Run(nothing, something).StdOut;
        }

        [Fact(Skip = Pending)]
        public void CatchingSomethingInEitherCounts() => Assert.Equal([One], Verdict(json, "caught"));

        [Fact(Skip = Pending)]
        public void ItIsNotAlsoListedAsNothing() => Assert.Empty(Verdict(json, "nothing"));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTwoCasesOfOneTest
    {
        readonly string json = Run(new MutationReport().Test("a", One).Test("b", One)
            .Mutant("Killed", ["a", "b"], "a").Mutant("Survived", ["b"]).Save()).StdOut;

        [Fact(Skip = Pending)]
        public void TheyAreOneTestThatCaughtSomething() => Assert.Equal([One], Verdict(json, "caught"));

        [Fact(Skip = Pending)]
        public void NeitherCaseIsListedAsNothing() => Assert.Empty(Verdict(json, "nothing"));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAMutantStrykerCannotTieToATest
    {
        readonly string json = Run(new MutationReport().Test("a", One).Test("b", Sibling).Test("c", Other)
            .Mutant("Killed", null, "a").Mutant("Survived", null).Save()).StdOut;

        [Fact(Skip = Pending)]
        public void ATestBesideOneThatCaughtItCaughtNothing() => Assert.Equal([Sibling], Verdict(json, "nothing"));

        [Fact(Skip = Pending)]
        public void ATestInAnotherClassIsNotChecked() => Assert.Equal([Other], Verdict(json, "notChecked"));
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioTheWording
    {
        readonly (int ExitCode, string StdOut, string StdErr) run =
            Run("--markdown", new MutationReport().Test("a", One).Mutant("Survived", ["a"]).Save());

        [Fact(Skip = Pending)]
        public void TheSummaryIsWritten() => Assert.Equal(0, run.ExitCode);

        [Fact(Skip = Pending)]
        public void NoTestIsCalledUseless() => Assert.DoesNotContain("useless", run.StdOut, StringComparison.OrdinalIgnoreCase);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioABrokenReport
    {
        readonly (int ExitCode, string StdOut, string StdErr) run;

        public ScenarioABrokenReport()
        {
            var path = Path.Combine(TempDir.CreateForProcessLifetime(), "mutation-report.json");
            File.WriteAllText(path, "{ not json");
            run = Run(path);
        }

        [Fact(Skip = Pending)]
        public void NamesTheFile() => Assert.Contains("mutation-report.json", run.StdErr, StringComparison.Ordinal);

        [Fact(Skip = Pending)]
        public void ExitsNonZero() => Assert.NotEqual(0, run.ExitCode);
    }
}
