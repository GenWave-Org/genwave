// gh-#165 — Dapper never hydrates Persona directly
//
// Persona is a positional record, so Dapper matches it by constructor arity: a query that misses one
// column throws at runtime, and no unit test catches it. Every persona query goes through PersonaRow.

using System.Text.RegularExpressions;
using GenWave.Architecture.Tests.Support;

namespace GenWave.Architecture.Tests.Specs;

public static class FeaturePersonaRowOnly
{
    public sealed class ScenarioNoQueryNamesPersonaAsItsRowType
    {
        // Built from parts so this file's own text can't match the scan.
        static readonly Regex DirectHydration = new(
            @"\bQuery\w*<" + "Persona" + @">\(", RegexOptions.CultureInvariant);

        readonly string[] hits = Directory
            .EnumerateFiles(Path.Combine(SolutionLocator.Root(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => DirectHydration.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(SolutionLocator.Root(), f))
            .ToArray();

        [Fact]
        public void ZeroFilesDoIt() => Assert.Empty(hits);
    }
}
