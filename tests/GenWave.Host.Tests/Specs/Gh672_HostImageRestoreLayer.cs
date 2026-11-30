// gh-#672 — the Host image's restore layer copies every src project, so a source edit reuses the cached NuGet restore.

using System.Text.RegularExpressions;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureHostImageRestoreLayer
{
    public sealed class ScenarioTheRestoreLayerIsBuilt
    {
        [Fact]
        public void EverySrcProjectIsCopiedBeforeTheRestore()
        {
            var root = RepoRootLocator.Find(AppContext.BaseDirectory);
            var dockerfile = File.ReadAllText(Path.Combine(root, "src", "GenWave.Host", "Dockerfile"));
            var restoreLayer = dockerfile[..dockerfile.IndexOf("RUN dotnet restore", StringComparison.Ordinal)];

            var copied = Regex.Matches(restoreLayer, @"^COPY (src/\S+\.csproj) ", RegexOptions.Multiline)
                .Select(match => match.Groups[1].Value)
                .ToHashSet(StringComparer.Ordinal);
            var projects = Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);

            Assert.Subset(copied, projects);
        }
    }
}
