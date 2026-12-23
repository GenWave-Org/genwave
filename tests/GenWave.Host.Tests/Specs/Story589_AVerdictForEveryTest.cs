// STORY-589 — A verdict for every test (SPEC F223.7–.9, F223.12 · PLAN T844)
//
// BDD specification — xUnit. Drives tools/mutation/verdicts.sh over small reports in Stryker's own shape.
// Contract: `verdicts.sh [--markdown] <report.json>...` prints {caught, nothing, notChecked, survivors}.

using System.Text.Json;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureAVerdictForEveryTest
{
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

    static IReadOnlyList<string> SurvivorFiles(string stdOut)
    {
        using var document = JsonDocument.Parse(stdOut);
        return document.RootElement.GetProperty("survivors").EnumerateArray()
            .Select(survivor => survivor.GetProperty("file").GetString() ?? "").ToList();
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

        [Fact]
        public void TheOneThatCaughtAMutantCaughtSomething() => Assert.Equal([One], Verdict(json, "caught"));

        [Fact]
        public void TheOneThatOnlyReachedASurvivorCaughtNothing() => Assert.Equal([Sibling], Verdict(json, "nothing"));

        [Fact]
        public void TheOneNoTestedMutantReachedIsNotChecked() => Assert.Equal([Other], Verdict(json, "notChecked"));

        [Fact]
        public void TheSummarySaysWorthALook() => Assert.Contains("worth a look", markdown, StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void TheSummaryNamesTheTestThatCaughtNothing() => Assert.Contains("ScenarioOne.Second", markdown, StringComparison.Ordinal);

        [Fact]
        public void TheSummaryNamesTheTestStrykerCouldNotTellAbout() => Assert.Contains("ScenarioTwo.Third", markdown, StringComparison.Ordinal);

        [Fact]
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

        [Fact]
        public void CatchingSomethingInEitherCounts() => Assert.Equal([One], Verdict(json, "caught"));

        [Fact]
        public void ItIsNotAlsoListedAsNothing() => Assert.Empty(Verdict(json, "nothing"));

        [Fact]
        public void TheMutantOneOfThemCaughtIsNotASurvivor() => Assert.Empty(SurvivorFiles(json));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioASurvivorInASourceProject
    {
        readonly string json = Run(new MutationReport().Test("a", One).Mutant("Survived", ["a"]).Save()).StdOut;

        [Fact]
        public void ItsPathStartsAtTheRepositoryRoot() => Assert.Equal(["src/GenWave.TalkRules/Sample.cs"], SurvivorFiles(json));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioASurvivorInAToolsProject
    {
        readonly string json = Run(new MutationReport().Of("tools/VoiceOff").Test("a", One).Mutant("Survived", ["a"]).Save()).StdOut;

        [Fact]
        public void ItsPathStartsAtTheRepositoryRoot() => Assert.Equal(["tools/VoiceOff/Sample.cs"], SurvivorFiles(json));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioMoreSurvivorsThanTheSummaryLists
    {
        const int ListLimit = 200;
        readonly string markdown;

        public ScenarioMoreSurvivorsThanTheSummaryLists()
        {
            var report = new MutationReport().Test("a", One);
            for (var mutant = 0; mutant <= ListLimit; mutant++)
                report.Mutant("Survived", ["a"]);
            markdown = Run("--markdown", report.Save()).StdOut;
        }

        [Fact]
        public void TheSummarySaysHowManyWereLeftOut() => Assert.Contains("\n1 more not shown.", markdown, StringComparison.Ordinal);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTwoCasesOfOneTest
    {
        readonly string json = Run(new MutationReport().Test("a", One).Test("b", One)
            .Mutant("Killed", ["a", "b"], "a").Mutant("Survived", ["b"]).Save()).StdOut;

        [Fact]
        public void TheyAreOneTestThatCaughtSomething() => Assert.Equal([One], Verdict(json, "caught"));

        [Fact]
        public void NeitherCaseIsListedAsNothing() => Assert.Empty(Verdict(json, "nothing"));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAMutantStrykerCannotTieToATest
    {
        readonly string json = Run(new MutationReport().Test("a", One).Test("b", Sibling).Test("c", Other)
            .Mutant("Killed", null, "a").Mutant("Survived", null).Save()).StdOut;

        [Fact]
        public void ATestBesideOneThatCaughtItCaughtNothing() => Assert.Equal([Sibling], Verdict(json, "nothing"));

        [Fact]
        public void ATestInAnotherClassIsNotChecked() => Assert.Equal([Other], Verdict(json, "notChecked"));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioATestThatOnlyReachedATimeout
    {
        readonly string json = Run(new MutationReport().Test("a", One).Mutant("Timeout", ["a"]).Save()).StdOut;

        [Fact]
        public void ItIsNotChecked() => Assert.Equal([One], Verdict(json, "notChecked"));
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioTheWording
    {
        readonly (int ExitCode, string StdOut, string StdErr) run =
            Run("--markdown", new MutationReport().Test("a", One).Mutant("Survived", ["a"]).Save());

        [Fact]
        public void TheSummaryIsWritten() => Assert.Equal(0, run.ExitCode);

        [Fact]
        public void NoTestIsCalledUseless() => Assert.DoesNotContain("useless", run.StdOut, StringComparison.OrdinalIgnoreCase);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioNoReport
    {
        readonly (int ExitCode, string StdOut, string StdErr) run = Run();

        [Fact]
        public void ExitsNonZero() => Assert.NotEqual(0, run.ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAnUnknownFlag
    {
        readonly (int ExitCode, string StdOut, string StdErr) run =
            Run("--verbose", new MutationReport().Test("a", One).Mutant("Survived", ["a"]).Save());

        [Fact]
        public void ExitsNonZero() => Assert.NotEqual(0, run.ExitCode);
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

        [Fact]
        public void NamesTheFile() => Assert.Contains("mutation-report.json", run.StdErr, StringComparison.Ordinal);

        [Fact]
        public void ExitsNonZero() => Assert.NotEqual(0, run.ExitCode);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioAMissingReport
    {
        readonly (int ExitCode, string StdOut, string StdErr) run = Run(
            new MutationReport().Test("a", One).Mutant("Survived", ["a"]).Save(),
            Path.Combine(TempDir.CreateForProcessLifetime(), "absent-report.json"));

        [Fact]
        public void NamesTheFile() => Assert.Contains("absent-report.json", run.StdErr, StringComparison.Ordinal);

        [Fact]
        public void ExitsNonZero() => Assert.NotEqual(0, run.ExitCode);

        [Fact]
        public void PrintsNoPartialResult() => Assert.Empty(run.StdOut);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioHostileTextInAReplacement
    {
        readonly string[] hostileLines = Run("--markdown", new MutationReport().Test("a", One)
                .Replacing("\"\"\n```\r\n<img src=x> | pwned").Mutant("Survived", ["a"]).Save())
            .StdOut.Split('\n').Where(line => line.Contains("pwned", StringComparison.Ordinal) || line.Contains("<img", StringComparison.Ordinal)).ToArray();

        [Fact]
        public void ItStaysOnOneLine() => Assert.Single(hostileLines);

        [Fact]
        public void ThatLineIsInsideACodeBlock() => Assert.All(hostileLines, line => Assert.StartsWith("    ", line, StringComparison.Ordinal));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioATextDirectionOverrideInAReplacement
    {
        readonly string markdown = Run("--markdown", new MutationReport().Test("a", One)
            .Replacing("\"ab\u202Ecd\"").Mutant("Survived", ["a"]).Save()).StdOut;

        [Fact]
        public void TheSummaryDoesNotCarryIt() => Assert.DoesNotContain("\u202E", markdown, StringComparison.Ordinal);
    }
}
