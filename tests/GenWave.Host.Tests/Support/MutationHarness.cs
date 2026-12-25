using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Runs <c>tools/mutation/run.sh</c> with a scripted <c>dotnet</c> (SPEC F223, STORY-588, STORY-591).
/// The fake Stryker keeps each config file it is given and answers with a ready-made report, so a spec
/// sees exactly what the real tool would have been asked to do. The script runs as a copy in a scratch
/// <see cref="Checkout"/>, because it moves and deletes files under <c>tests/*/bin</c>. For
/// <c>--changed</c> the checkout is a real git repository, cut off from the machine's git settings.
/// </summary>
internal sealed class MutationHarness
{
    const string DotnetStub = """
        # Moves the fake clock on; see ClockStub.
        pass() { echo $(( $(cat "$MUTATION_STUB_DIR/clock" 2>/dev/null || echo 0) + ${1:-0} )) > "$MUTATION_STUB_DIR/clock"; }
        [ "${1-} ${2-}" != "tool restore" ] || { nice > "$MUTATION_STUB_DIR/niceness-script"; pass "${MUTATION_STUB_SETUP_SECONDS:-}"; exit 0; }
        if [ "${1-}" = test ]; then
          printf '%s\n' "$*" >> "$MUTATION_STUB_DIR/list.log"
          if [ -n "${MUTATION_STUB_STOPPED_WHILE_LISTING:-}" ]; then
            # The script is the topmost of this process's parents that runs run.sh.
            script=$PPID
            while up=$(awk '/^PPid:/ { print $2 }' "/proc/$script/status") &&
              grep -qa 'mutation/run\.sh' "/proc/$up/cmdline"; do script=$up; done
            sleep 20 & nap=$!
            trap 'kill "$nap"; : > "$MUTATION_STUB_DIR/listing-stopped"; exit 143' TERM
            ! grep -qa 'mutation/run\.sh' "/proc/$script/cmdline" || kill -TERM "$script"
            wait "$nap"
          fi
          echo 'The following Tests are available:'
          [ -n "${MUTATION_STUB_LISTS_NOTHING:-}" ] || echo '    Sample.FeatureSample+ScenarioOne.CatchesIt'
          [ -z "${MUTATION_STUB_LISTING_FAILS:-}" ] || exit 1
          exit 0
        fi
        nice > "$MUTATION_STUB_DIR/niceness-stryker"
        pass "${MUTATION_STUB_RUN_SECONDS:-}"
        # As a mutant might: a closed folder in the home. Only ever in a home the script made itself.
        case "$HOME" in
          "$TMPDIR"*/home.*) mkdir -p "$HOME/closed/inside" && : > "$HOME/closed/inside/file" && chmod 000 "$HOME/closed" ;;
        esac
        if [ -n "${MUTATION_STUB_STOPPED_WHILE_RUNNING:-}" ]; then
          # Every process between the script and this one handed over with exec.
          sleep 20 & nap=$!
          trap 'kill "$nap"; exit 143' TERM
          ! grep -qa 'mutation/run\.sh' "/proc/$PPID/cmdline" || kill -TERM "$PPID"
          wait "$nap"
        fi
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
        [ -z "${MUTATION_STUB_NO_TEST_MATCHES:-}" ] || { echo '[WRN] No test cases matched `test-case-filter`. Skipping this project.'; exit 1; }
        report="$MUTATION_STUB_DIR/report-$project"
        [ -f "$report" ] || report="$MUTATION_STUB_REPORT"
        mkdir -p "$out/reports"
        cat "$report" > "$out/reports/mutation-report.json"
        """;

    /// <summary><c>timeout</c> reports 124 when the limit passes; every other call runs the command.
    /// It notes the seconds it was given: its arguments are <c>-k 30 &lt;seconds&gt; &lt;command&gt;</c>.</summary>
    const string TimeoutStub = """
        case " $* " in
          *" test "*)
            echo "$3" >> "$MUTATION_STUB_DIR/listing-limits.log"
            [ -z "${MUTATION_STUB_LISTING_TIMES_OUT:-}" ] || exit 124 ;;
          *" stryker "*)
            echo "$3" >> "$MUTATION_STUB_DIR/limits.log"
            left=0
            for old in $(cut -f1 "$MUTATION_STUB_DIR/home.log" 2>/dev/null); do [ ! -e "$old" ] || left=$((left + 1)); done
            printf '%s\t%s\t%s\t%s\t%s\t%s\n' "$HOME" "$(find "$HOME" -mindepth 1 | wc -l)" "$left" \
              "${XDG_CONFIG_HOME-}${XDG_DATA_HOME-}${XDG_CACHE_HOME-}${XDG_STATE_HOME-}${XDG_RUNTIME_DIR-}" "${NUGET_PACKAGES-}" "${DOTNET_CLI_HOME-}" >> "$MUTATION_STUB_DIR/home.log" ;;
        esac
        [ -z "${MUTATION_STUB_TIMES_OUT:-}" ] || exit 124
        while [ $# -gt 0 ]; do case "$1" in -k|-s) shift 2 ;; -*) shift ;; *) break ;; esac; done
        shift
        exec "$@"
        """;

    /// <summary><c>date +%s</c> reads a clock that only the fake <c>dotnet</c> moves; every other call works.</summary>
    const string ClockStub = """
        [ "$*" != +%s ] || { cat "$MUTATION_STUB_DIR/clock" 2>/dev/null || echo 0; exit 0; }
        exec /usr/bin/date "$@"
        """;

    /// <summary><c>mktemp</c> that cannot make a home folder; every other call works.</summary>
    const string NoHomeMktempStub = """
        case "$*" in */home.*) exit 1 ;; esac
        exec /usr/bin/mktemp "$@"
        """;

    /// <summary>Sends the script a TERM signal as it starts to remove its own work folder.</summary>
    const string StoppingChmodStub = """
        case "${!#}" in
          */home.*) ;;
          */tmp.*) ! grep -qa 'mutation/run\.sh' "/proc/$PPID/cmdline" || kill -TERM "$PPID" ;;
        esac
        exec /usr/bin/chmod "$@"
        """;

    /// <summary>The last line a failing fake Stryker writes to its log.</summary>
    public const string LastWords = "fake stryker: the build broke";

    readonly string stubDir = TempDir.CreateForProcessLifetime();
    string? baseCommit;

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

    /// <summary>How long the tool restore, before the first run, takes on a fake clock.</summary>
    public int? SetupTakesSeconds { get; init; }

    /// <summary>How long each fake Stryker run takes on a fake clock.</summary>
    public int? RunTakesSeconds { get; init; }

    /// <summary>The <c>dotnet test --list-tests</c> of the fake suite runs into its time limit.</summary>
    public bool ListingTimesOut { get; init; }

    /// <summary>The files changed since <see cref="BaseCommit"/>, one path per line. Those under
    /// <c>tests/</c> that the real repository has are copied into the checkout; any other file
    /// gets a placeholder, except that one the spec made with <see cref="Write"/> or <see cref="Link"/> stays.</summary>
    public string ChangedFiles { get; init; } = "";

    /// <summary>One more changed file, taken as it is: its name may hold a line break.</summary>
    public string? OddlyNamedChange { get; init; }

    /// <summary>Files made after the last commit and never added, one path per line.</summary>
    public string UntrackedFiles { get; init; } = "";

    /// <summary>Starts the script from a linked worktree of the checkout.</summary>
    public bool FromLinkedWorktree { get; init; }

    /// <summary>The commit <c>origin/main</c> points at, before every change of the spec.</summary>
    public string BaseCommit => baseCommit ??= StartHistory();

    /// <summary>After <see cref="ForkBase"/>: the last commit the forked branch and <c>HEAD</c> share.</summary>
    public string ForkPoint { get; private set; } = "";

    /// <summary>The <c>dotnet test --list-tests</c> of the fake suite names no test.</summary>
    public bool SuiteListsNothing { get; init; }

    /// <summary>The <c>dotnet test --list-tests</c> of the fake suite exits 1.</summary>
    public bool ListingFails { get; init; }

    /// <summary>While the fake suite lists its tests, the script gets a TERM signal.</summary>
    public bool StoppedWhileListing { get; init; }

    /// <summary>While a fake Stryker run is going on, the script gets a TERM signal.</summary>
    public bool StoppedWhileRunning { get; init; }

    /// <summary><c>mktemp</c> fails for every home folder.</summary>
    public bool NoHomeCanBeMade { get; init; }

    /// <summary>While the script removes its work folder, it gets a TERM signal.</summary>
    public bool StoppedWhileCleaningUp { get; init; }

    /// <summary>Each fake Stryker run fails the way the real one does when its filter matches no test.</summary>
    public bool NoTestMatches { get; init; }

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
        if (args.Contains("--changed"))
            CommitChanges();
        CompleteCheckout();
        foreach (var path in Lines(UntrackedFiles))
            WriteIfMissing(path);

        string[] tools = ["jq", "git", "nice", "mkdir", "cp", "basename", "realpath", "cksum", "ln", "xargs", "uniq", "tee", "chmod"];
        // A stub must not be written over a linked tool: the write would go through to the real one.
        var bin = ScriptProcess.MakeBinDir(Cores is null ? [.. tools, "nproc"] : tools);
        if (Cores is { } cores)
            ScriptProcess.AddStub(bin, "nproc", $"echo {cores}");
        ScriptProcess.AddStub(bin, "dotnet", DotnetStub);
        ScriptProcess.AddStub(bin, "timeout", TimeoutStub);
        if (SetupTakesSeconds is not null || RunTakesSeconds is not null)
            ReplaceTool(bin, "date", ClockStub);
        if (NoHomeCanBeMade)
            ReplaceTool(bin, "mktemp", NoHomeMktempStub);
        if (StoppedWhileCleaningUp)
            ReplaceTool(bin, "chmod", StoppingChmodStub);
        var env = new Dictionary<string, string>(GitEnvironment())
        {
            ["XDG_CONFIG_HOME"] = Path.Combine(stubDir, "xdg-config"),
            ["XDG_DATA_HOME"] = Path.Combine(stubDir, "xdg-data"),
            ["XDG_CACHE_HOME"] = Path.Combine(stubDir, "xdg-cache"),
            ["XDG_STATE_HOME"] = Path.Combine(stubDir, "xdg-state"),
            ["XDG_RUNTIME_DIR"] = Path.Combine(stubDir, "xdg-runtime"),
            // A caller may keep the dotnet settings in the home folder.
            ["DOTNET_CLI_HOME"] = CallersHome,
            ["TMPDIR"] = Path.GetTempPath(),
            ["MUTATION_STUB_DIR"] = stubDir,
            ["MUTATION_STUB_REPORT"] = ReportPath,
            ["MUTATION_STUB_CRASHES_ON"] = CrashesOn,
            ["MUTATION_STUB_MUTATES"] = Mutates,
            ["MUTATION_STUB_LAST_WORDS"] = LastWords,
            ["MUTATION_STUB_SETUP_SECONDS"] = $"{SetupTakesSeconds}",
            ["MUTATION_STUB_RUN_SECONDS"] = $"{RunTakesSeconds}",
        };
        if (ListingTimesOut)
            env["MUTATION_STUB_LISTING_TIMES_OUT"] = "1";
        if (SuiteListsNothing)
            env["MUTATION_STUB_LISTS_NOTHING"] = "1";
        if (ListingFails)
            env["MUTATION_STUB_LISTING_FAILS"] = "1";
        if (StoppedWhileListing)
            env["MUTATION_STUB_STOPPED_WHILE_LISTING"] = "1";
        if (StoppedWhileRunning)
            env["MUTATION_STUB_STOPPED_WHILE_RUNNING"] = "1";
        if (NoTestMatches)
            env["MUTATION_STUB_NO_TEST_MATCHES"] = "1";
        if (StrykerExitCode is not null)
            env["MUTATION_STUB_EXIT"] = StrykerExitCode;
        if (RunsOutOfTime)
            env["MUTATION_STUB_TIMES_OUT"] = "1";
        var script = Path.Combine(FromLinkedWorktree ? AddWorktree() : Checkout, "tools", "mutation", "run.sh");
        // An inherited GIT_DIR, as inside a git hook, would point the script at another repository.
        return ScriptProcess.RunWithEmptyEnvironment(script, bin, env, [.. args, "--out", OutDir]);
    }

    /// <summary>The link goes first: a stub written over it would go through to the real tool.</summary>
    static void ReplaceTool(string bin, string tool, string stub)
    {
        File.Delete(Path.Combine(bin, tool));
        ScriptProcess.AddStub(bin, tool, stub);
    }

    /// <summary>Writes a file of the checkout, say a changed test file that only the spec has.</summary>
    public MutationHarness Write(string path, string content)
    {
        File.WriteAllText(PrepareFile(path), content);
        return this;
    }

    /// <summary>Makes a file of the checkout a symbolic link to another one of it.</summary>
    public MutationHarness Link(string path, string target)
    {
        File.CreateSymbolicLink(PrepareFile(path), Path.Combine(Checkout, target));
        return this;
    }

    /// <summary>Makes <paramref name="branch"/> leave from a commit after <see cref="BaseCommit"/> and go
    /// one commit further, as a base branch that moved on.</summary>
    public MutationHarness ForkBase(string branch)
    {
        _ = BaseCommit;
        Git("commit", "--quiet", "--allow-empty", "-m", "shared");
        ForkPoint = Git("rev-parse", "HEAD");
        Git("branch", branch, Git("commit-tree", "HEAD^{tree}", "-p", ForkPoint, "-m", "moved on"));
        return this;
    }

    /// <summary>Whether the script asked the suite for its list of tests.</summary>
    public bool ListedTests => File.Exists(Path.Combine(stubDir, "list.log"));

    /// <summary>The arguments of each listing, one per line. Throws when the script never asked.</summary>
    public string Listings() => File.ReadAllText(Path.Combine(stubDir, "list.log"));

    /// <summary>Whether the signal reached the listing before it ended by itself.</summary>
    public bool ListingWasStopped => File.Exists(Path.Combine(stubDir, "listing-stopped"));

    /// <summary>The time limit, in seconds, of each Stryker run that started, in order.</summary>
    public IReadOnlyList<int> Limits() => SecondsIn("limits.log");

    /// <summary>The time limit, in seconds, of each listing that started, in order.</summary>
    public IReadOnlyList<int> ListingLimits() => SecondsIn("listing-limits.log");

    IReadOnlyList<int> SecondsIn(string log)
    {
        var path = Path.Combine(stubDir, log);
        return File.Exists(path) ? File.ReadAllLines(path).Select(line => int.Parse(line, CultureInfo.InvariantCulture)).ToList() : [];
    }

    /// <summary>Whether <c>dotnet tool restore</c> ran.</summary>
    public bool RestoredTools => File.Exists(Path.Combine(stubDir, "niceness-script"));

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

    /// <summary>The home folder the script was started with.</summary>
    public string CallersHome => stubDir;

    /// <summary>What each Stryker run was started with: its home folder, how many entries that held, how
    /// many homes of earlier runs still existed, and the XDG, NuGet and dotnet folders. Throws when Stryker never started.</summary>
    public IReadOnlyList<(string Home, int Entries, int EarlierHomesLeft, string XdgFolders, string NuGetPackages, string DotnetCliHome)> Homes() =>
        File.ReadAllLines(Path.Combine(stubDir, "home.log")).Select(line => line.Split('\t'))
            .Select(field => (field[0], int.Parse(field[1], CultureInfo.InvariantCulture),
                int.Parse(field[2], CultureInfo.InvariantCulture), field[3], field[4], field[5]))
            .ToList();

    /// <summary>The slice of every run Stryker started, in the order of <see cref="Configs"/>, which holds for fewer than ten.</summary>
    public IReadOnlyList<int> SlicesRun() =>
        Paths().Where(path => Path.GetFileName(path) != "config.json")
            .Select(path => int.Parse(path[(path.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture))
            .ToList();

    /// <summary>A map of one made-up suite, <c>GenWave.Tiny.Tests</c>, split into <paramref name="slices"/>.</summary>
    public MutationHarness SplitTinySuite(int slices) => Write("tools/mutation/suites.json",
        $$"""{"suites":[{"tests":"GenWave.Tiny.Tests","sources":[{"project":"src/GenWave.TalkRules","slices":{{slices}},"minutes":1}]}]}""");

    /// <summary>Copies the real test files of a suite. Copies, because the script changes files under <c>bin</c>.</summary>
    public MutationHarness CopyTestsOf(string suite)
    {
        foreach (var path in TestFilesOf(suite))
            File.Copy(Path.Combine(Repo, path), PrepareFile(path), overwrite: true);
        return this;
    }

    /// <summary>The C# files of a real test project, from the repository root, without <c>bin</c> and <c>obj</c>.</summary>
    public static IReadOnlyList<string> TestFilesOf(string suite)
    {
        var folder = Path.Combine(Repo, "tests", suite);
        return Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(folder, path))
            .Where(path => !path.StartsWith("bin/", StringComparison.Ordinal) && !path.StartsWith("obj/", StringComparison.Ordinal))
            .Select(path => Path.Combine("tests", suite, path))
            .ToList();
    }

    /// <summary>Throws when there is no summary: a "does not contain" check would otherwise pass.</summary>
    public string Summary()
    {
        var path = Path.Combine(OutDir, "summary.md");
        return File.Exists(path) ? File.ReadAllText(path) : throw new InvalidOperationException("run.sh wrote no summary.md");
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

    string PrepareFile(string path)
    {
        var source = new DirectoryInfo(Path.Combine(Checkout, "src"));
        if (path.StartsWith("src/", StringComparison.Ordinal) && source.LinkTarget is not null)
            throw new InvalidOperationException($"{path} would be written into the real src folder");
        var file = Path.Combine(Checkout, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file) ?? Checkout);
        return file;
    }

    void WriteIfMissing(string path)
    {
        if (File.Exists(Path.Combine(Checkout, path)))
            return;
        var original = Path.Combine(Repo, path);
        var copy = path.StartsWith("tests/", StringComparison.Ordinal) && File.Exists(original);
        Write(path, copy ? File.ReadAllText(original) : "// Changed.\n");
    }

    string StartHistory()
    {
        // An empty template: no hooks and no exclude file.
        Git("init", "--quiet", "--template=", "--initial-branch=main");
        Git("add", "--", "tools");
        Git("commit", "--quiet", "-m", "base");
        Git("update-ref", "refs/remotes/origin/main", "HEAD");
        return Git("rev-parse", "HEAD");
    }

    /// <summary>Commits the changed files by name, so git never touches the link to the real <c>src</c>.</summary>
    void CommitChanges()
    {
        _ = BaseCommit;
        string[] changed = OddlyNamedChange is { } odd ? [.. Lines(ChangedFiles), odd] : Lines(ChangedFiles);
        if (changed.Length == 0)
            return;
        foreach (var path in changed)
            WriteIfMissing(path);
        Git(["add", "--", .. changed]);
        Git("commit", "--quiet", "-m", "change");
    }

    string AddWorktree()
    {
        var folder = Path.Combine(TempDir.CreateForProcessLifetime(), "linked");
        _ = BaseCommit;
        Git("worktree", "add", "--quiet", "--detach", folder);
        return folder;
    }

    /// <summary>No settings, hooks or signing of this machine, and a made-up author.</summary>
    Dictionary<string, string> GitEnvironment() => new()
    {
        ["HOME"] = stubDir,
        ["GIT_CONFIG_GLOBAL"] = "/dev/null",
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        ["GIT_AUTHOR_NAME"] = "Spec",
        ["GIT_AUTHOR_EMAIL"] = "spec@example.invalid",
        ["GIT_COMMITTER_NAME"] = "Spec",
        ["GIT_COMMITTER_EMAIL"] = "spec@example.invalid",
    };

    /// <summary>Runs the real git in the checkout and returns what it printed, trimmed.</summary>
    string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = Checkout, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in (string[])["--literal-pathspecs", "-c", "core.hooksPath=/dev/null", .. args])
            start.ArgumentList.Add(arg);
        start.Environment.Clear();
        foreach (var (name, value) in GitEnvironment())
            start.Environment[name] = value;

        using var process = Process.Start(start) ?? throw new InvalidOperationException("git did not start");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0
            ? output.Trim()
            : throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error.GetAwaiter().GetResult()}");
    }

    static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}
