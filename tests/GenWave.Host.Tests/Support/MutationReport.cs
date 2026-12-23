using System.Text.Json;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Writes small Stryker JSON reports in the shape 5.2.0 produces (SPEC F223.7). A mutant with
/// <c>coveredBy: null</c> is one Stryker couldn't tie to a test: the real report leaves the field out.
/// </summary>
internal sealed class MutationReport
{
    readonly List<object> tests = [];
    readonly List<object> mutants = [];
    string replacement = "false";

    const string RepoRoot = "/home/runner/work/genwave/genwave";
    string project = "src/GenWave.TalkRules";

    /// <summary>The project Stryker mutated, relative to the repository root.</summary>
    public MutationReport Of(string projectPath)
    {
        project = projectPath;
        return this;
    }

    public MutationReport Test(string id, string name)
    {
        tests.Add(new { id, name });
        return this;
    }

    /// <summary>The replacement code every later mutant carries.</summary>
    public MutationReport Replacing(string code)
    {
        replacement = code;
        return this;
    }

    public MutationReport Mutant(string status, string[]? coveredBy, params string[] killedBy)
    {
        var mutant = new Dictionary<string, object>
        {
            ["id"] = mutants.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["mutatorName"] = "Boolean mutation",
            ["replacement"] = replacement,
            ["location"] = new { start = new { line = 42, column = 9 }, end = new { line = 42, column = 13 } },
            ["status"] = status,
            ["killedBy"] = killedBy,
        };
        if (coveredBy is null)
            mutant["static"] = true;
        else
            mutant["coveredBy"] = coveredBy;
        mutants.Add(mutant);
        return this;
    }

    /// <summary>Saves the report in a folder of its own and returns the file's path.</summary>
    public string Save()
    {
        var path = Path.Combine(TempDir.CreateForProcessLifetime(), "mutation-report.json");
        var projectRoot = $"{RepoRoot}/{project}";
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            schemaVersion = "2",
            thresholds = new { high = 80, low = 60 },
            projectRoot,
            files = new Dictionary<string, object> { [$"{projectRoot}/Sample.cs"] = new { language = "cs", source = "", mutants } },
            testFiles = new Dictionary<string, object> { [$"{RepoRoot}/tests/GenWave.TalkRules.Tests/Specs/Sample.cs"] = new { language = "cs", source = "", tests } },
        }));
        return path;
    }
}
