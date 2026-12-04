namespace GenWave.Architecture.Tests.Support;

/// <summary>
/// Every solution project's compiled assembly (<c>src/*</c> and <c>tests/*</c>), found in the SAME
/// Configuration/TargetFramework output folder this test run itself lives in — the input an IL
/// call-site scan needs to cover test helpers as well as production code (gh-#828).
///
/// Fail-closed: a project folder whose assembly is missing throws rather than being skipped, because
/// a scan that quietly covers fewer assemblies than exist is exactly the fail-open pin it replaces.
/// Architecture.Tests.csproj carries build-order <c>ProjectReference</c>s to the test projects so
/// <c>dotnet test</c> on this project alone still builds them.
/// </summary>
internal static class BuiltAssemblies
{
    public static IReadOnlyList<string> Paths { get; } = Locate();

    static IReadOnlyList<string> Locate()
    {
        var targetFramework = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = targetFramework.Parent
            ?? throw new InvalidOperationException(
                $"\"{AppContext.BaseDirectory}\" has no Configuration directory above its TargetFramework one.");

        var root = SolutionLocator.Root();
        var paths = new List<string>();
        foreach (var projectDirectory in new[] { "src", "tests" }
            .SelectMany(group => Directory.EnumerateDirectories(Path.Combine(root, group))))
        {
            var projectName = Path.GetFileName(projectDirectory);
            var assemblyPath = Path.Combine(
                projectDirectory, "bin", configuration.Name, targetFramework.Name, $"{projectName}.dll");
            if (!File.Exists(assemblyPath))
            {
                throw new FileNotFoundException(
                    $"No built assembly for \"{projectName}\" at \"{assemblyPath}\" — build the solution " +
                    "so the call-site scan sees every project.",
                    assemblyPath);
            }

            paths.Add(assemblyPath);
        }

        return paths;
    }
}
