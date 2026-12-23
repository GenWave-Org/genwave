using System.Globalization;
using System.Text.Json;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Runs <c>tools/mutation/run.sh</c> with a scripted <c>dotnet</c> and <c>git</c> (SPEC F223, STORY-588,
/// STORY-591). The fake Stryker keeps each config file it is given and answers with a ready-made report,
/// so a spec sees exactly what the real tool would have been asked to do. The script runs as a copy in a
/// scratch <see cref="Checkout"/>, because it moves and deletes files under <c>tests/*/bin</c>.
/// </summary>
internal sealed class MutationHarness
{
    const string DotnetStub = """
        [ "${1-} ${2-}" != "tool restore" ] || { nice > "$MUTATION_STUB_DIR/niceness-script"; exit 0; }
        nice > "$MUTATION_STUB_DIR/niceness-stryker"
        built="${MUTATION_STUB_MUTATES:-}"
        if [ -n "$built" ]; then
          [ -f "$built.stryker-unchanged" ] || cp "$built" "$built.stryker-unchanged"
          printf mutated > "$built"
        fi
        n=$(find "$MUTATION_STUB_DIR" -name 'config-*.json' | wc -l)
        out=""
        while [ $# -gt 0 ]; do
          case "$1" in
            -f|--config-file) cat "$2" > "$MUTATION_STUB_DIR/config-$n.json"; printf '%s\n' "$2" >> "$MUTATION_STUB_DIR/paths.log"; shift ;;
            -O|--output) out="$2"; printf '%s\n' "$2" >> "$MUTATION_STUB_DIR/paths.log"; shift ;;
          esac
          shift
        done
        [ -z "${MUTATION_STUB_EXIT:-}" ] || { echo "$MUTATION_STUB_LAST_WORDS"; exit "$MUTATION_STUB_EXIT"; }
        project=$(jq -r '."stryker-config".project' "$MUTATION_STUB_DIR/config-$n.json")
        [ "$project" != "${MUTATION_STUB_CRASHES_ON:-}" ] || exit 1
        report="$MUTATION_STUB_DIR/report-$project"
        [ -f "$report" ] || report="$MUTATION_STUB_REPORT"
        mkdir -p "$out/reports"
        cat "$report" > "$out/reports/mutation-report.json"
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

    /// <summary>The last line a failing fake Stryker writes to its log.</summary>
    public const string LastWords = "fake stryker: the build broke";

    readonly string stubDir = TempDir.CreateForProcessLifetime();

    public string OutDir { get; set; } = TempDir.CreateForProcessLifetime();

    /// <summary>
    /// The scratch tree the script runs in: a copy of <c>tools/mutation</c>, to which <see cref="Run"/> adds
    /// an empty folder per suite of its map and, unless the spec made its own <c>src</c>, a link to the real
    /// one. Deleting the tree removes that link, never what it points at.
    /// </summary>
    public string Checkout { get; } = CopyTools();

    /// <summary>The project file whose Stryker run crashes; the others answer as usual.</summary>
    public string CrashesOn { get; init; } = "";
    public string? StrykerExitCode { get; init; }
    public bool RunsOutOfTime { get; init; }
    public string ChangedFiles { get; init; } = "";

    /// <summary>A built file, relative to the test project, that each fake Stryker run backs up (unless a
    /// backup exists, as the real one does) and overwrites.</summary>
    public string Mutates { get; init; } = "";

    /// <summary>What <c>nproc</c> answers; the machine's own count when not set.</summary>
    public int? Cores { get; init; }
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
        CompleteCheckout();
        string[] tools = ["jq", "nice", "mkdir", "cp", "basename", "realpath", "cksum", "ln", "xargs", "uniq", "tee"];
        // A stub must not be written over a linked tool: the write would go through to the real one.
        var bin = ScriptProcess.MakeBinDir(Cores is null ? [.. tools, "nproc"] : tools);
        if (Cores is { } cores)
            ScriptProcess.AddStub(bin, "nproc", $"echo {cores}");
        ScriptProcess.AddStub(bin, "dotnet", DotnetStub);
        ScriptProcess.AddStub(bin, "git", GitStub);
        ScriptProcess.AddStub(bin, "timeout", TimeoutStub);
        var env = new Dictionary<string, string>
        {
            ["MUTATION_STUB_DIR"] = stubDir,
            ["MUTATION_STUB_REPORT"] = ReportPath,
            ["MUTATION_STUB_CHANGED"] = ChangedFiles,
            ["MUTATION_STUB_CRASHES_ON"] = CrashesOn,
            ["MUTATION_STUB_MUTATES"] = Mutates,
            ["MUTATION_STUB_LAST_WORDS"] = LastWords,
        };
        if (StrykerExitCode is not null)
            env["MUTATION_STUB_EXIT"] = StrykerExitCode;
        if (RunsOutOfTime)
            env["MUTATION_STUB_TIMES_OUT"] = "1";
        return ScriptProcess.Run(Path.Combine(Checkout, "tools", "mutation", "run.sh"), bin, null, env, [.. args, "--out", OutDir]);
    }

    /// <summary>Gives the runs of one project file (say <c>GenWave.Core.csproj</c>) a report of their own.</summary>
    public MutationHarness Answering(string project, MutationReport report)
    {
        File.Copy(report.Save(), Path.Combine(stubDir, $"report-{project}"));
        return this;
    }

    /// <summary>How nice the script itself and the last Stryker run were.</summary>
    public (int Script, int Stryker) Niceness() => (ReadNiceness("script"), ReadNiceness("stryker"));

    int ReadNiceness(string of) =>
        int.Parse(File.ReadAllText(Path.Combine(stubDir, $"niceness-{of}")), CultureInfo.InvariantCulture);

    /// <summary>The <c>result.json</c> of one run, by its folder under the suite (<c>GenWave.Core</c>, <c>GenWave.Host-3</c>).</summary>
    public JsonElement Result(string suite, string run)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(OutDir, suite, run, "result.json")));
        return document.RootElement.Clone();
    }

    /// <summary>The <c>stryker-config</c> object of every run, in file name order (<c>config-10</c> comes before <c>config-2</c>).</summary>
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
    public static IReadOnlyList<(string Suite, string Source, int Slices)> Pairs() => PairsIn(Repo);

    static IReadOnlyList<(string Suite, string Source, int Slices)> PairsIn(string tree)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(tree, "tools", "mutation", "suites.json")));
        return document.RootElement.GetProperty("suites").EnumerateArray()
            .SelectMany(suite => suite.GetProperty("sources").EnumerateArray().Select(source =>
                (suite.GetProperty("tests").GetString() ?? "", source.GetProperty("project").GetString() ?? "", source.GetProperty("slices").GetInt32())))
            .ToList();
    }

    static string CopyTools()
    {
        var tree = TempDir.CreateForProcessLifetime();
        var tools = Directory.CreateDirectory(Path.Combine(tree, "tools", "mutation")).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(Repo, "tools", "mutation")))
            File.Copy(file, Path.Combine(tools, Path.GetFileName(file)));
        return tree;
    }

    void CompleteCheckout()
    {
        var source = Path.Combine(Checkout, "src");
        if (!Path.Exists(source))
            Directory.CreateSymbolicLink(source, Path.Combine(Repo, "src"));
        foreach (var (suite, _, _) in PairsIn(Checkout))
            Directory.CreateDirectory(Path.Combine(Checkout, "tests", suite));
    }
}
