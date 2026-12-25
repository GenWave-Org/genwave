// STORY-201 — One launcher, every topology
//
// BDD specification — xUnit (SPEC F78.10). Drives the real ./launch.sh via Process.
//
// Contract these specs pin: launch.sh gains a `--dry-run` flag that prints the exact
// compose command plan (one command per line, prefixed "plan> ") and exits 0 without
// touching Docker — so every preset is assertable with no daemon, no teardown, no
// stack. The sad path (BUILD=1 under GW_PRESET=home) must error before any docker invocation,
// dry-run or not. No spec here needs the docker CLI; none carry Category=Integration.

using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureLaunchScriptPresets
{
    // --dry-run only, driving the real toolchain on the developer's own PATH, not a scratch
    // bin — ScriptProcess still starts the child from its sanitized environment (gh-#776).
    static readonly string RealPath = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";

    static (int ExitCode, string StdOut, string StdErr) RunLaunch(
        IReadOnlyDictionary<string, string>? extraEnv, params string[] args) =>
        ScriptProcess.Run("launch.sh", RealPath, extraEnv: extraEnv, args: args);

    static (int ExitCode, string StdOut, string StdErr) RunLaunchUnderHome(
        IReadOnlyDictionary<string, string>? extraEnv, params string[] args)
    {
        var envFile = Path.Combine(TempDir.CreateForProcessLifetime(), ".env");
        File.WriteAllText(envFile, "GW_PRESET=home\n");
        return ScriptProcess.Run("launch.sh", RealPath, envFile, extraEnv, args);
    }

    static string[] PlanLines(string stdOut) =>
        stdOut.Split('\n').Where(l => l.StartsWith("plan> ", StringComparison.Ordinal)).ToArray();

    [Trait("Category", "Script")]
    public static class ScenarioDevFlowPlan
    {
        static readonly Lazy<(int ExitCode, string StdOut, string StdErr)> Run =
            new(() => RunLaunch(null, "--dry-run"));

        [Fact]
        public static void Plan_tears_the_stack_down_first()
        {
            // Given no arguments (dev flow)  When --dry-run  Then the plan starts with teardown
            Assert.Contains(PlanLines(Run.Value.StdOut), l => l.Contains("compose down", StringComparison.Ordinal));
        }

        [Fact]
        public static void Plan_brings_db_up_before_the_full_stack()
        {
            var lines = PlanLines(Run.Value.StdOut);
            var dbUp = Array.FindIndex(lines, l => l.Contains("up", StringComparison.Ordinal) && l.TrimEnd().EndsWith(" db", StringComparison.Ordinal));
            var fullUp = Array.FindLastIndex(lines, l => l.Contains("up", StringComparison.Ordinal));
            Assert.True(dbUp >= 0 && fullUp > dbUp, $"expected db-first up ordering; plan:\n{Run.Value.StdOut}");
        }

        [Fact]
        public static void Plan_runs_migrations()
        {
            Assert.Contains(PlanLines(Run.Value.StdOut), l => l.Contains("migrate.sh", StringComparison.Ordinal));
        }

        [Fact]
        public static void Plan_omits_the_demo_overlay()
        {
            Assert.DoesNotContain(PlanLines(Run.Value.StdOut), l => l.Contains("compose." + "demo", StringComparison.Ordinal));
        }

        [Fact]
        public static void Plan_omits_pull()
        {
            Assert.DoesNotContain(PlanLines(Run.Value.StdOut), l => l.Contains("compose pull", StringComparison.Ordinal));
        }
    }

    [Trait("Category", "Script")]
    public static class ScenarioHomePresetFlowPlan
    {
        static readonly Lazy<(int ExitCode, string StdOut, string StdErr)> Run =
            new(() => RunLaunchUnderHome(null, "--dry-run"));

        [Fact]
        public static void Plan_pulls_published_images()
        {
            Assert.Contains(PlanLines(Run.Value.StdOut), l => l.Contains("compose", StringComparison.Ordinal) && l.Contains("pull", StringComparison.Ordinal));
        }

        [Fact]
        public static void Plan_uses_the_pins_overlay_throughout()
        {
            Assert.All(
                PlanLines(Run.Value.StdOut).Where(l => l.Contains("compose", StringComparison.Ordinal)),
                l => Assert.Contains("compose.pinned.yaml", l, StringComparison.Ordinal));
        }

        [Fact]
        public static void Plan_runs_migrate_with_the_overlay_flags()
        {
            Assert.Contains(PlanLines(Run.Value.StdOut), l =>
                l.Contains("migrate.sh", StringComparison.Ordinal) && l.Contains("compose.pinned.yaml", StringComparison.Ordinal));
        }

        [Fact]
        public static void Plan_never_builds()
        {
            Assert.DoesNotContain(PlanLines(Run.Value.StdOut), l => l.Contains("--build", StringComparison.Ordinal) || l.Contains("compose build", StringComparison.Ordinal));
        }
    }

    [Trait("Category", "Script")]
    public static class ScenarioProfileMergePlan
    {
        static readonly Lazy<(int ExitCode, string StdOut, string StdErr)> Run =
            new(() => RunLaunch(
                new Dictionary<string, string> { ["COMPOSE_PROFILES"] = "admin" },
                "--with", "logging,fallback", "--dry-run"));

        [Fact]
        public static void Effective_profiles_keep_the_env_profiles()
        {
            // launch.sh --dry-run prints the effective profile set as "plan-profiles> a,b,c"
            Assert.Contains("admin", ProfilesLine(), StringComparison.Ordinal);
        }

        [Fact]
        public static void Effective_profiles_include_logging()
        {
            Assert.Contains("logging", ProfilesLine(), StringComparison.Ordinal);
        }

        [Fact]
        public static void Effective_profiles_include_fallback()
        {
            Assert.Contains("fallback", ProfilesLine(), StringComparison.Ordinal);
        }

        static string ProfilesLine() =>
            Run.Value.StdOut.Split('\n').FirstOrDefault(l => l.StartsWith("plan-profiles> ", StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"no plan-profiles line in:\n{Run.Value.StdOut}");
    }

    [Trait("Category", "Script")]
    public static class ScenarioPresetsCompose
    {
        static readonly Lazy<(int ExitCode, string StdOut, string StdErr)> Run =
            new(() => RunLaunchUnderHome(null, "--with", "logging", "--dry-run"));

        [Fact]
        public static void The_home_launch_uses_the_pins_overlay()
        {
            Assert.Contains(PlanLines(Run.Value.StdOut), l => l.Contains("compose.pinned.yaml", StringComparison.Ordinal));
        }

        [Fact]
        public static void The_home_launch_activates_the_logging_profile()
        {
            var profiles = Run.Value.StdOut.Split('\n').FirstOrDefault(l => l.StartsWith("plan-profiles> ", StringComparison.Ordinal)) ?? "";
            Assert.Contains("logging", profiles, StringComparison.Ordinal);
        }
    }

    [Trait("Category", "Script")]
    public static class ScenarioHelpIsPlain
    {
        static readonly Lazy<(int ExitCode, string StdOut, string StdErr)> Run =
            new(() => RunLaunch(null, "--help"));

        [Fact]
        public static void Help_is_plain_usage_with_no_dev_ids()
        {
            Assert.Equal(0, Run.Value.ExitCode);
            Assert.Contains("Usage:", Run.Value.StdOut, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"SPEC F|STORY-|gh-#|\bT\d{3}\b|(?i:topology)", Run.Value.StdOut);
        }
    }

    [Trait("Category", "Script")]
    public static class SadPathBuildUnderHome
    {
        static readonly Lazy<(int ExitCode, string StdOut, string StdErr)> Run =
            new(() => RunLaunchUnderHome(new Dictionary<string, string> { ["BUILD"] = "1" }));

        [Fact]
        public static void Exits_non_zero_before_touching_the_stack()
        {
            Assert.NotEqual(0, Run.Value.ExitCode);
        }

        [Fact]
        public static void Names_the_conflict()
        {
            Assert.Contains("GW_PRESET", Run.Value.StdOut + Run.Value.StdErr, StringComparison.Ordinal);
        }
    }
}
