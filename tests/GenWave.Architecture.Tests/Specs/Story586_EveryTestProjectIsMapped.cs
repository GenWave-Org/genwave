// STORY-586 — Every test project is mapped for mutation testing (SPEC F223.1, F223.2 · PLAN T841)
//
// BDD specification — xUnit. Reads the two files that ship: the tool manifest and the suite map.

using System.Text.Json;
using GenWave.Architecture.Tests.Support;

namespace GenWave.Architecture.Tests.Specs;

public static class FeatureEveryTestProjectIsMappedForMutationTesting
{
    const string Pending = "pending: T841";

    static string Root => SolutionLocator.Root();

    static JsonElement ReadJson(params string[] parts)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine([Root, .. parts])));
        return document.RootElement.Clone();
    }

    static JsonElement Map() => ReadJson("tools", "mutation", "suites.json");

    static IEnumerable<string> Names(string list) =>
        Map().GetProperty(list).EnumerateArray().Select(entry => entry.GetProperty("tests").GetString() ?? "");

    static IEnumerable<JsonElement> Pairs() =>
        Map().GetProperty("suites").EnumerateArray().SelectMany(suite => suite.GetProperty("sources").EnumerateArray());

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioTheToolIsPinned
    {
        [Fact(Skip = Pending)]
        public void TheManifestNamesAnExactVersion() =>
            Assert.Matches(@"^\d+\.\d+\.\d+$", ReadJson(".config", "dotnet-tools.json")
                .GetProperty("tools").GetProperty("dotnet-stryker").GetProperty("version").GetString());
    }

    public sealed class ScenarioTheMapCoversTheRepo
    {
        [Fact(Skip = Pending)]
        public void EveryTestProjectIsListedOrExcluded()
        {
            var projects = Directory.GetDirectories(Path.Combine(Root, "tests"), "*.Tests").Select(path => Path.GetFileName(path));

            Assert.Empty(projects.Except(Names("suites").Concat(Names("excluded"))));
        }

        [Fact(Skip = Pending)]
        public void EveryListedSourceFolderExists() =>
            Assert.DoesNotContain(Pairs(), pair => !Directory.Exists(Path.Combine(Root, pair.GetProperty("project").GetString() ?? "missing")));

        [Fact(Skip = Pending)]
        public void EveryPairHasASliceCount() =>
            Assert.DoesNotContain(Pairs(), pair => pair.GetProperty("slices").GetInt32() < 1);

        [Fact(Skip = Pending)]
        public void EveryPairHasATimeLimit() =>
            Assert.DoesNotContain(Pairs(), pair => pair.GetProperty("minutes").GetInt32() < 1);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioAMapThatContradictsItself
    {
        [Fact(Skip = Pending)]
        public void NoProjectIsBothListedAndExcluded() => Assert.Empty(Names("suites").Intersect(Names("excluded")));

        [Fact(Skip = Pending)]
        public void NoProjectIsExcludedWithoutAReason() =>
            Assert.DoesNotContain(Map().GetProperty("excluded").EnumerateArray(),
                entry => string.IsNullOrWhiteSpace(entry.GetProperty("reason").GetString()));
    }
}
