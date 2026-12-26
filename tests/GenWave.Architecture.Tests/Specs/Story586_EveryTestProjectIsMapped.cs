// STORY-586 — Every test project is mapped for mutation testing (SPEC F223.1, F223.2, F223.16a · PLAN T841, T847a, T850)
//
// BDD specification — xUnit. Reads the two files that ship: the tool manifest and the suite map.

using System.Text.Json;
using System.Xml.Linq;
using GenWave.Architecture.Tests.Support;

namespace GenWave.Architecture.Tests.Specs;

public static class FeatureEveryTestProjectIsMappedForMutationTesting
{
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

    static HashSet<string> DirectReferences(string testProject)
    {
        var folder = Path.Combine(Root, "tests", testProject);
        return XDocument.Load(Path.Combine(folder, $"{testProject}.csproj"))
            .Descendants("ProjectReference")
            .Select(reference => reference.Attribute("Include")?.Value.Replace('\\', Path.DirectorySeparatorChar) ?? "")
            .Select(include => Path.GetDirectoryName(Path.GetFullPath(include, folder)) ?? "")
            .ToHashSet(StringComparer.Ordinal);
    }

    static IEnumerable<string> IndirectPairs() =>
        from suite in Map().GetProperty("suites").EnumerateArray()
        let tests = suite.GetProperty("tests").GetString() ?? ""
        let references = DirectReferences(tests)
        from pair in suite.GetProperty("sources").EnumerateArray()
        let source = pair.GetProperty("project").GetString() ?? ""
        where !references.Contains(Path.GetFullPath(source, Root))
        select $"{tests} -> {source}";

    static IEnumerable<string> IgnoreLists() =>
        from suite in Map().GetProperty("suites").EnumerateArray()
        let tests = suite.GetProperty("tests").GetString() ?? ""
        from pair in suite.GetProperty("sources").EnumerateArray()
        where pair.TryGetProperty("ignore", out _)
        let kinds = pair.GetProperty("ignore").EnumerateArray().Select(kind => kind.GetString())
        select $"{tests} -> {pair.GetProperty("project").GetString()}: {string.Join(", ", kinds)}";

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioTheToolIsPinned
    {
        [Fact]
        public void TheManifestNamesAnExactVersion() =>
            Assert.Matches(@"^\d+\.\d+\.\d+$", ReadJson(".config", "dotnet-tools.json")
                .GetProperty("tools").GetProperty("dotnet-stryker").GetProperty("version").GetString());
    }

    public sealed class ScenarioTheMapCoversTheRepo
    {
        [Fact]
        public void EveryTestProjectIsListedOrExcluded()
        {
            var projects = Directory.GetDirectories(Path.Combine(Root, "tests"), "*.Tests").Select(path => Path.GetFileName(path));

            Assert.Empty(projects.Except(Names("suites").Concat(Names("excluded"))));
        }

        [Fact]
        public void EveryListedTestProjectHasASource() =>
            Assert.DoesNotContain(Map().GetProperty("suites").EnumerateArray(), suite => suite.GetProperty("sources").GetArrayLength() == 0);

        [Fact]
        public void EveryListedSourceFolderExists() =>
            Assert.DoesNotContain(Pairs(), pair => !Directory.Exists(Path.Combine(Root, pair.GetProperty("project").GetString() ?? "missing")));

        [Fact]
        public void EveryListedSourceIsADirectReference()
        {
            var indirect = string.Join(", ", IndirectPairs());

            Assert.True(indirect.Length == 0, $"Not referenced directly: {indirect}");
        }

        [Fact]
        public void EveryPairHasASliceCount() =>
            Assert.DoesNotContain(Pairs(), pair => pair.GetProperty("slices").GetInt32() < 1);

        [Fact]
        public void EveryPairHasATimeLimit() =>
            Assert.DoesNotContain(Pairs(), pair => pair.GetProperty("minutes").GetInt32() < 1);

        [Fact]
        public void EverySplitPairSaysHowManySlicesANight() =>
            Assert.DoesNotContain(Pairs().Where(pair => pair.GetProperty("slices").GetInt32() > 1), pair =>
                !pair.TryGetProperty("perNight", out var perNight)
                || perNight.GetInt32() < 1 || perNight.GetInt32() > pair.GetProperty("slices").GetInt32());

        [Fact]
        public void NoWholePairSaysHowManySlicesANight() =>
            Assert.DoesNotContain(Pairs(), pair => pair.GetProperty("slices").GetInt32() == 1 && pair.TryGetProperty("perNight", out _));

        [Fact]
        public void OnlyHostLeavesOutKindsOfChangeAndOnlyText() =>
            Assert.Equal(["GenWave.Host.Tests -> src/GenWave.Host: string"], IgnoreLists());
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioAMapThatContradictsItself
    {
        [Fact]
        public void NoProjectIsBothListedAndExcluded() => Assert.Empty(Names("suites").Intersect(Names("excluded")));

        [Fact]
        public void NoProjectIsExcludedWithoutAReason() =>
            Assert.DoesNotContain(Map().GetProperty("excluded").EnumerateArray(),
                entry => string.IsNullOrWhiteSpace(entry.GetProperty("reason").GetString()));
    }
}
