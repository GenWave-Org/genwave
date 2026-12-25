using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

/// <summary>
/// gh-#591: preflight WARNs (never blocks) when a Pi's config.txt carries clock/voltage overrides
/// or <c>vcgencmd get_throttled</c> reports undervoltage/throttling. A Pi 5 at arm_freq=2900 was
/// chased for days as a power supply, NVMe and load problem.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Category", "Script")]
public static class FeaturePreflightPiOverclock
{
    const string Script = "set -euo pipefail; . tools/preflight.sh; preflight_pi_overclock";

    static (int ExitCode, string StdOut) Run(string? configText, string? throttled = null)
    {
        var bin = ScriptProcess.MakeBinDir();
        if (throttled is not null)
            ScriptProcess.AddStub(bin, "vcgencmd", $"""[ "${"{"}1:-{"}"}" = get_throttled ] && echo "{throttled}" """);

        var env = new Dictionary<string, string>();
        var dir = TempDir.CreateForProcessLifetime();
        var config = Path.Combine(dir, "config.txt");
        if (configText is not null) File.WriteAllText(config, configText);
        env["GW_PICONFIG_FILE"] = config;

        var scriptPath = Path.Combine(TempDir.CreateForProcessLifetime(), "run.sh");
        File.WriteAllText(scriptPath, Script);
        var (exitCode, stdOut, _) = ScriptProcess.Run(scriptPath, bin, extraEnv: env);
        return (exitCode, stdOut);
    }

    const string Stock = "[all]\ndtparam=audio=on\n#arm_freq=2900\nforce_turbo=0\n";

    [Fact]
    public static void An_arm_freq_override_warns_naming_it_and_never_blocks()
    {
        var (exitCode, stdOut) = Run(Stock + "arm_freq=2900\nover_voltage_delta = 50000\n");

        Assert.Equal(0, exitCode);
        Assert.Contains("WARN  Pi clock", stdOut);
        Assert.Contains("arm_freq=2900 over_voltage_delta=50000", stdOut);
        Assert.Contains("power supply", stdOut);
        Assert.Contains("HARDWARE.md", stdOut);
    }

    [Theory]
    [InlineData("throttled=0x50005")]
    [InlineData("throttled=0x50000")]
    public static void A_nonzero_throttle_report_warns(string reply)
    {
        var (exitCode, stdOut) = Run(Stock, reply);

        Assert.Equal(0, exitCode);
        Assert.Contains("WARN  Pi clock", stdOut);
        Assert.Contains("get_throttled reports 0x5000", stdOut);
    }

    [Fact]
    public static void A_stock_clock_with_a_clean_throttle_report_passes()
    {
        var (exitCode, stdOut) = Run(Stock, "throttled=0x0");

        Assert.Equal(0, exitCode);
        Assert.Contains("PASS  Pi clock", stdOut);
        Assert.Contains("stock clock, get_throttled 0x0", stdOut);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("garbage output")]
    public static void A_missing_or_unreadable_vcgencmd_is_skipped(string? reply)
    {
        var (exitCode, stdOut) = Run(Stock, reply);

        Assert.Equal(0, exitCode);
        Assert.Contains("PASS  Pi clock", stdOut);
        Assert.DoesNotContain("get_throttled", stdOut);
    }

    [Fact]
    public static void No_config_txt_means_not_a_pi_and_records_nothing()
    {
        var (exitCode, stdOut) = Run(configText: null, throttled: "throttled=0x50005");

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("Pi clock", stdOut);
    }
}
