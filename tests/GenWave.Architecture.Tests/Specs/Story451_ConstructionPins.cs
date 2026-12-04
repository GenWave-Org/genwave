// STORY-451 — One construction path — the pins (gh-#401 · SPEC F184.3–F184.5 · PLAN T510, T513, T514)
//
// BDD specification — xUnit. AC4 scans the built src/ and tests/ assemblies' IL for calls to the Orchestrator's constructor;
// AC5 reads Host.Tests' csproj and file list; AC8 reflects the TestSupport assembly for [Fact] methods.
//
// GREEN at T514: T513 already un-skipped ScenarioHostTestsAfterTheMove's three facts.
// ScenarioTheCallSiteScanForConstruction's facts land here, now that AddGenWaveOrchestration's own
// factory registration is the second (and last) construction site alongside OrchestratorBuilder.

using System.Reflection;
using System.Xml.Linq;
using GenWave.Architecture.Tests.Support;

namespace GenWave.Architecture.Tests.Specs;

public static class FeatureConstructionPins
{
    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    public sealed class ScenarioTheCallSiteScanForConstruction
    {
        // Given: every built src/ and tests/ assembly's IL scanned for calls to the Orchestrator's
        // constructor (Support/ConstructorCallSiteScan.cs, gh-#828) — a semantic scan, so a
        // target-typed `new(...)` in a test helper is seen like any other. The result is cached in
        // Support/OrchestratorConstructionSites.cs so this file and Story460_TheOrchestratorAfter.cs's
        // own set-equality fact read the SAME scan rather than two copies that could drift apart.
        static readonly IReadOnlySet<string> callers = OrchestratorConstructionSites.Callers;

        /// <summary>AC4 — the builder is one site</summary>
        [Fact]
        public void HitsOrchestratorBuilder() => Assert.Contains(OrchestratorConstructionSites.Builder, callers);

        /// <summary>AC4 — AddOrchestration is the other site</summary>
        [Fact]
        public void HitsTheServiceCollectionExtensions() => Assert.Contains(OrchestratorConstructionSites.Root, callers);

        /// <summary>AC4 — exactly two types call it</summary>
        [Fact]
        public void HitsNothingElse() => Assert.Equal(2, callers.Count);

        /// <summary>The scan sees target-typed <c>new()</c> — direct and inside a lambda — against a
        /// stand-in constructor, attributed to the outermost declaring type. Without this the two
        /// facts above could stay green over a scan that sees nothing.</summary>
        [Fact]
        public void SeesTargetTypedNewAgainstAProbeConstructor()
        {
            var probeAssembly = typeof(TargetTypedConstructionCaller).Assembly.Location;

            var found = ConstructorCallSiteScan.CallingTypes(
                [probeAssembly],
                typeof(TargetTypedConstructionSubject).Namespace ?? string.Empty,
                nameof(TargetTypedConstructionSubject));

            Assert.Equal([typeof(TargetTypedConstructionCaller).FullName], found);
        }
    }

    public sealed class ScenarioHostTestsAfterTheMove
    {
        // Given: GenWave.Host.Tests.csproj and its file tree

        static readonly string HostTestsDir =
            Path.Combine(SolutionLocator.Root(), "tests", "GenWave.Host.Tests");

        /// <summary>AC5 — the ProjectReference is present</summary>
        [Fact]
        public void ReferencesTestSupport()
        {
            var csprojPath = Path.Combine(HostTestsDir, "GenWave.Host.Tests.csproj");
            var csproj = XDocument.Load(csprojPath);

            var referencesTestSupport = csproj.Descendants("ProjectReference")
                .Select(reference => reference.Attribute("Include")?.Value)
                .Any(include => include is not null
                    && include.EndsWith("GenWave.TestSupport.csproj", StringComparison.Ordinal));

            Assert.True(referencesTestSupport, $"{csprojPath} carries no ProjectReference to GenWave.TestSupport");
        }

        /// <summary>AC5 — the duplicate fake is deleted</summary>
        [Fact]
        public void NoLongerCarriesFakeRenderBudgetProvider() =>
            Assert.Empty(Directory.EnumerateFiles(HostTestsDir, "FakeRenderBudgetProvider.cs", SearchOption.AllDirectories));

        /// <summary>AC5 — the duplicate fake is deleted</summary>
        [Fact]
        public void NoLongerCarriesFakeBoundaryBiasProvider() =>
            Assert.Empty(Directory.EnumerateFiles(HostTestsDir, "FakeBoundaryBiasProvider.cs", SearchOption.AllDirectories));
    }

    public sealed class ScenarioTheSupportAssembly
    {
        // Given: GenWave.TestSupport reflected

        /// <summary>AC8 — the project carries fakes, not facts</summary>
        [Fact]
        public void HasNoFactMethods()
        {
            var assembly = typeof(GenWave.TestSupport.AssemblyMarker).Assembly;

            var factMethods = assembly.GetTypes()
                .SelectMany(type => type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(method => method.GetCustomAttributes(inherit: true)
                    .Any(attribute => attribute is Xunit.FactAttribute))
                .ToList();

            Assert.Empty(factMethods);
        }
    }
}
