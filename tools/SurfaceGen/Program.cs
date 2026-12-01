// gh-#822 — regenerate the GenWave.Abstractions public-surface baseline (Fixtures/README.md, STORY-431 AC6).
//
//   Release build of this commit:  dotnet run --project tools/SurfaceGen -c Release -- <version>
//   Published package's dll:       dotnet run --project tools/SurfaceGen -c Release -- <version> --nupkg-dll <path to lib/net10.0/GenWave.Abstractions.dll>
//
// Writes tests/GenWave.Host.Tests/Fixtures/abstractions-<version>-surface.txt and prints the line diff
// against the newest other baseline: the added and removed counts go in the PR body, and removals must be zero.

using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using GenWave.Host.Tests.Support;

if (args.Length is not (1 or 3) || (args.Length == 3 && args[1] != "--nupkg-dll") || !Regex.IsMatch(args[0], @"\A\d+\.\d+\.\d+\z"))
{
    Console.Error.WriteLine("Usage: SurfaceGen <major.minor.patch> [--nupkg-dll <path to the published GenWave.Abstractions.dll>]");
    return 64;
}

var version = args[0];
Assembly assembly;
string provenance;

if (args.Length == 3)
{
    var dll = Path.GetFullPath(args[2]);
    if (!File.Exists(dll))
    {
        Console.Error.WriteLine($"No file at {dll}.");
        return 66;
    }

    // An isolated context, so the published dll never collides with the project-referenced build of the same name.
    assembly = new AssemblyLoadContext("published-abstractions", isCollectible: false).LoadFromAssemblyPath(dll);
    provenance = $"the PUBLISHED genwave.abstractions.{version}.nupkg's lib/net10.0/GenWave.Abstractions.dll";
}
else
{
    assembly = typeof(GenWave.Abstractions.Playout.EnergyRange).Assembly;
    var configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
    if (configuration != "Release")
    {
        Console.Error.WriteLine($"Abstractions was built as '{configuration}'. Run with -c Release.");
        return 65;
    }

    provenance = "the release commit's own Release build of src/GenWave.Abstractions";
}

var lines = PublicSurface.Of(assembly);
var fixtures = Path.Combine(RepoRoot(), "tests", "GenWave.Host.Tests", "Fixtures");
var path = Path.Combine(fixtures, $"abstractions-{version}-surface.txt");
var header = $"# GenWave.Abstractions {version} public surface, from {provenance}, enumerated by PublicSurface.Of";

File.WriteAllText(path, string.Join('\n', [header, .. lines]) + "\n");
Console.WriteLine($"Wrote {path} ({lines.Count} lines).");

var previous = Directory.GetFiles(fixtures, "abstractions-*-surface.txt")
    .Where(file => !string.Equals(file, path, StringComparison.Ordinal))
    .Select(file => (file, version: Version.Parse(Path.GetFileName(file)["abstractions-".Length..^"-surface.txt".Length])))
    .OrderByDescending(pair => pair.version)
    .Select(pair => pair.file)
    .FirstOrDefault();

if (previous is null)
{
    Console.WriteLine("No earlier baseline to diff against.");
    return 0;
}

var before = File.ReadAllLines(previous).Skip(1).ToList();
var added = PublicSurface.ExcessOf(lines, before);
var removed = PublicSurface.ExcessOf(before, lines);

Console.WriteLine($"vs {Path.GetFileName(previous)}: +{added.Count} added, -{removed.Count} removed");
foreach (var line in added)
    Console.WriteLine($"+ {line}");
foreach (var line in removed)
    Console.WriteLine($"- {line}");

if (removed.Count > 0)
{
    Console.Error.WriteLine("Removals are a breaking change: that needs a major bump, not a new baseline.");
    return 1;
}

return 0;

static string RepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "GenWave.sln")))
            return dir.FullName;

    throw new InvalidOperationException("GenWave.sln not found above the tool's output folder.");
}
