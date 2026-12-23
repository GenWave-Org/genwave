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

    public const string SourceFile = "src/GenWave.TalkRules/Sample.cs";

    public MutationReport Test(string id, string name)
    {
        tests.Add(new { id, name });
        return this;
    }

    public MutationReport Mutant(string status, string[]? coveredBy, params string[] killedBy)
    {
        var mutant = new Dictionary<string, object>
        {
            ["id"] = mutants.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["mutatorName"] = "Boolean mutation",
            ["replacement"] = "false",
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
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            schemaVersion = "2",
            thresholds = new { high = 80, low = 60 },
            files = new Dictionary<string, object> { [SourceFile] = new { language = "cs", source = "", mutants } },
            testFiles = new Dictionary<string, object> { ["tests/GenWave.TalkRules.Tests/Specs/Sample.cs"] = new { language = "cs", source = "", tests } },
        }));
        return path;
    }
}
