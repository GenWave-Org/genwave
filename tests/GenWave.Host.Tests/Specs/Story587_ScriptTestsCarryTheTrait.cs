// STORY-587 — Tests that run a repo script carry Category=Script (SPEC F223.4, F223.6 · PLAN T842)
//
// BDD specification — xUnit. The guard reads the spec files themselves; the sad paths feed it samples.

using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureScriptTestsCarryTheTrait
{
    static string Repo => RepoRootLocator.Find(AppContext.BaseDirectory);
    static string ReadRepoFile(params string[] parts) => File.ReadAllText(Path.Combine([Repo, .. parts]));

    /// <summary>
    /// Reads the Specs folders only: no test class outside them starts a script today.
    /// GenWave.Architecture.Tests is left out: it is excluded from mutation testing (F223.2).
    /// </summary>
    static IEnumerable<string> SpecFiles() =>
        Directory.GetDirectories(Path.Combine(Repo, "tests"), "*.Tests")
            .Where(project => Path.GetFileName(project) != "GenWave.Architecture.Tests")
            .Select(project => Path.Combine(project, "Specs"))
            .Where(Directory.Exists)
            .SelectMany(specs => Directory.EnumerateFiles(specs, "*.cs", SearchOption.AllDirectories));

    /// <summary>Built from nameof, so this file doesn't look like one that starts a script.</summary>
    static string Sample(string attribute, string body, string modifier = "sealed") => $$"""
        public static class FeatureSample
        {
            {{attribute}}
            public {{modifier}} class ScenarioSample
            {
                [Fact]
                public void SomeFact() => {{body}};
            }
        }
        """;

    static readonly string RunsAScript = nameof(ScriptProcess) + ".Run(script, bin)";

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioTheRepoAsItShips
    {
        [Fact]
        public void EveryClassInAScriptFileCarriesTheTrait() =>
            Assert.Empty(SpecFiles().SelectMany(file => ScriptTraitConventionGuard.FindViolations(File.ReadAllText(file))
                .Select(name => $"{Path.GetFileName(file)}: {name}")));

        [Fact]
        public void ContributingNamesTheTrait() =>
            Assert.Contains("`Category=Script`", ReadRepoFile("CONTRIBUTING.md"), StringComparison.Ordinal);
    }

    /// <summary>Story439 holds the links from ci.yml to tools/ci-tests.sh and the script's tier 1 filter.</summary>
    public sealed class ScenarioAPullRequest
    {
        readonly string script = ReadRepoFile("tools", "ci-tests.sh");

        [Fact]
        public void PullRequestsStillRunThem() =>
            Assert.Matches("(?m)^tier1=\"Category!=Integration\"$", script);

        [Fact]
        public void NoRunLeavesThemOut() => Assert.DoesNotMatch(@"(?i)category\s*![=~]\s*script", script);
    }

    public sealed class ScenarioAMarkedClass
    {
        [Fact]
        public void IsNotNamed() =>
            Assert.Empty(ScriptTraitConventionGuard.FindViolations(Sample("[Trait(\"Category\", \"Script\")]", RunsAScript)));
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioAnUnmarkedClass
    {
        [Fact]
        public void IsNamed() =>
            Assert.Equal(["ScenarioSample"], ScriptTraitConventionGuard.FindViolations(Sample("", RunsAScript)));
    }

    public sealed class ScenarioAFileThatStartsNoScript
    {
        [Fact]
        public void NamesNothing() =>
            Assert.Empty(ScriptTraitConventionGuard.FindViolations(Sample("", "Assert.True(true)")));
    }

    public sealed class ScenarioAnUnmarkedStaticClass
    {
        [Fact]
        public void IsNamed() =>
            Assert.Equal(["ScenarioSample"], ScriptTraitConventionGuard.FindViolations(Sample("", RunsAScript, "static")));
    }

    public sealed class ScenarioACommentUnderTheTrait
    {
        [Fact]
        public void IsNotNamed() =>
            Assert.Empty(ScriptTraitConventionGuard.FindViolations(Sample("[Trait(\"Category\", \"Script\")]\n    // Why it is slow.", RunsAScript)));
    }

    public sealed class ScenarioTheHelperReachedByReflection
    {
        [Fact]
        public void IsNamed() =>
            Assert.Equal(["ScenarioSample"], ScriptTraitConventionGuard.FindViolations(
                Sample("", "Load(\"GenWave.Host.Tests.Support." + nameof(ScriptProcess) + "\")")));
    }
}
