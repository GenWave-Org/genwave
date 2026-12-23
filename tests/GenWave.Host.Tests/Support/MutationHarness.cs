using System.Text.Json;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Runs <c>tools/mutation/run.sh</c> with a scripted <c>dotnet</c> and <c>git</c> (SPEC F223, STORY-588,
/// STORY-591). The fake Stryker keeps each config file it is given and answers with a ready-made report,
/// so a spec sees exactly what the real tool would have been asked to do.
/// </summary>
internal sealed class MutationHarness
{
    const string DotnetStub = """
        n=$(find "$MUTATION_STUB_DIR" -name 'config-*.json' | wc -l)
        out=""
        while [ $# -gt 0 ]; do
          case "$1" in
            -f|--config-file) cat "$2" > "$MUTATION_STUB_DIR/config-$n.json"; printf '%s\n' "$2" >> "$MUTATION_STUB_DIR/paths.log"; shift ;;
            -O|--output) out="$2"; printf '%s\n' "$2" >> "$MUTATION_STUB_DIR/paths.log"; shift ;;
          esac
          shift
        done
        [ -z "${MUTATION_STUB_EXIT:-}" ] || exit "$MUTATION_STUB_EXIT"
        mkdir -p "$out/reports"
        cat "$MUTATION_STUB_REPORT" > "$out/reports/mutation-report.json"
        """;

    /// <summary><c>timeout</c> reports 124 when the limit passes; every other call runs the command.</summary>
    const string TimeoutStub = """
        [ -z "${MUTATION_STUB_TIMES_OUT:-}" ] || exit 124
        while [ $# -gt 0 ]; do case "$1" in -k|-s) shift 2 ;; -*) shift ;; *) break ;; esac; done
        shift
        exec "$@"
        """;

    const string GitStub = """
        case "$*" in
          *diff*) printf '%s' "${MUTATION_STUB_CHANGED:-}" ;;
          *merge-base*|*rev-parse*) echo "0123456789abcdef0123456789abcdef01234567" ;;
        esac
        """;

    readonly string stubDir = TempDir.CreateForProcessLifetime();

    public string OutDir { get; } = TempDir.CreateForProcessLifetime();
    public string? StrykerExitCode { get; init; }
    public bool RunsOutOfTime { get; init; }
    public string ChangedFiles { get; init; } = "";
    public string ReportPath { get; init; } = new MutationReport()
        .Test("a", "Sample.FeatureSample+ScenarioOne.CatchesIt")
        .Test("b", "Sample.FeatureSample+ScenarioTwo.CatchesNothing")
        .Test("c", "Sample.FeatureSample+ScenarioThree.NeverReached")
        .Mutant("Killed", ["a"], "a")
        .Mutant("Survived", ["b"])
        .Save();

    public static string Repo => RepoRootLocator.Find(AppContext.BaseDirectory);

    public (int ExitCode, string StdOut, string StdErr) Run(params string[] args)
    {
        var bin = ScriptProcess.MakeBinDir("jq", "nice", "mkdir", "cp", "basename", "realpath", "nproc", "cksum", "ln", "xargs", "uniq", "tee");
        ScriptProcess.AddStub(bin, "dotnet", DotnetStub);
        ScriptProcess.AddStub(bin, "git", GitStub);
        ScriptProcess.AddStub(bin, "timeout", TimeoutStub);
        var env = new Dictionary<string, string>
        {
            ["MUTATION_STUB_DIR"] = stubDir,
            ["MUTATION_STUB_REPORT"] = ReportPath,
            ["MUTATION_STUB_CHANGED"] = ChangedFiles,
        };
        if (StrykerExitCode is not null)
            env["MUTATION_STUB_EXIT"] = StrykerExitCode;
        if (RunsOutOfTime)
            env["MUTATION_STUB_TIMES_OUT"] = "1";
        return ScriptProcess.Run(Path.Combine(Repo, "tools", "mutation", "run.sh"), bin, null, env, [.. args, "--out", OutDir]);
    }

    /// <summary>The <c>stryker-config</c> object of every run, in order.</summary>
    public IReadOnlyList<JsonElement> Configs() =>
        Directory.GetFiles(stubDir, "config-*.json").Order(StringComparer.Ordinal).Select(file =>
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return document.RootElement.GetProperty("stryker-config").Clone();
        }).ToList();

    /// <summary>As <see cref="Configs"/>, but throws when Stryker never started: a check over every
    /// run would otherwise pass on an empty list.</summary>
    public IReadOnlyList<JsonElement> StartedConfigs() =>
        Configs() is { Count: > 0 } configs ? configs : throw new InvalidOperationException("run.sh never started Stryker");

    /// <summary>Every config and output path Stryker was given.</summary>
    public IReadOnlyList<string> Paths()
    {
        var log = Path.Combine(stubDir, "paths.log");
        return File.Exists(log) ? File.ReadAllLines(log) : [];
    }

    public string Summary()
    {
        var path = Path.Combine(OutDir, "summary.md");
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }

    /// <summary>The pairs in <c>tools/mutation/suites.json</c>, as (test project, source folder, slices).</summary>
    public static IReadOnlyList<(string Suite, string Source, int Slices)> Pairs()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repo, "tools", "mutation", "suites.json")));
        return document.RootElement.GetProperty("suites").EnumerateArray()
            .SelectMany(suite => suite.GetProperty("sources").EnumerateArray().Select(source =>
                (suite.GetProperty("tests").GetString() ?? "", source.GetProperty("project").GetString() ?? "", source.GetProperty("slices").GetInt32())))
            .ToList();
    }
}
