// STORY-590 — Two copies of a test never share a database (PLAN T843a)
//
// BDD specification — xUnit. Stryker runs copies of a test side by side. If a compose project name lost
// its random part, two copies would share a database, and the clash would count as a caught mutant.
// No Docker: the name is only a string.

using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureEveryTestDatabaseHasItsOwnName
{
    public sealed class ScenarioALongPrefix
    {
        static string Prefix(int length) => "genwave-".PadRight(length, 'x');

        [Theory]
        [InlineData(23)]
        [InlineData(30)]
        [InlineData(100)]
        public void TwoNamesFromTheSamePrefixDiffer(int length) =>
            Assert.NotEqual(ComposeProcess.ProjectName(Prefix(length)), ComposeProcess.ProjectName(Prefix(length)));

        [Theory]
        [InlineData(23)]
        [InlineData(30)]
        [InlineData(100)]
        public void TheNameStartsWithTheWholePrefix(int length) =>
            Assert.StartsWith(Prefix(length), ComposeProcess.ProjectName(Prefix(length)), StringComparison.Ordinal);

        [Theory]
        [InlineData(23)]
        [InlineData(30)]
        [InlineData(100)]
        public void TheRandomPartHasEightCharacters(int length) =>
            Assert.Equal(8, ComposeProcess.ProjectName(Prefix(length)).Length - (Prefix(length).Length + 1));
    }
}
