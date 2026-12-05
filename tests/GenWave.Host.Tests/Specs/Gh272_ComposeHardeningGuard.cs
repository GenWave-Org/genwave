// gh-#272 (steps 1+2) — every compose service drops all capabilities and sets no-new-privileges; api runs non-root
//
// BDD specification — xUnit. Drives the real guard script (tools/check-compose-hardening.sh)
// via Process, Story203 idiom: the real-render pass carries Category=Integration; hand-built
// --config-file fixtures run in the ordinary suite.
//
// Invariant under guard: across every file set x profile combination the repo renders, each
// service carries security_opt `no-new-privileges:true` and cap_drop containing ALL.

using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureComposeHardeningGuard
{
    static readonly string RealPath = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";

    static (int ExitCode, string StdOut, string StdErr) RunGuardScript(params string[] args) =>
        ScriptProcess.Run(
            "tools/check-compose-hardening.sh", RealPath,
            // Same as Story203: pin the ambient profile set empty so a dev box's env can't
            // leak services into the guard's "none:" render.
            extraEnv: new Dictionary<string, string> { ["COMPOSE_PROFILES"] = "" },
            args: args);

    public static class ScenarioCurrentConfigPasses
    {
        [Fact]
        [Trait("Category", "Integration")]
        public static void Guard_exits_zero_across_all_renders()
        {
            // Given the real compose files (the guard renders every file set x profile itself)
            // When  the guard runs with no arguments
            // Then  it exits 0: every service is hardened
            var (exitCode, stdOut, stdErr) = RunGuardScript();

            Assert.True(exitCode == 0, $"expected exit 0, got {exitCode}\nstdout:\n{stdOut}\nstderr:\n{stdErr}");
        }
    }

    public static class SadPathRegressions
    {
        const string Hardened = "\"security_opt\": [\"no-new-privileges:true\"], \"cap_drop\": [\"ALL\"]";

        // api must name a non-root user (step 2); every other fixture's api uses this.
        const string ApiAsUser = Hardened + ", \"user\": \"1654:1654\"";

        static string Render(params string[] services) => "{\"services\": {" + string.Join(", ", services) + "}}";

        static (int ExitCode, string Output) RunAgainstFixture(string fixtureJson)
        {
            var fixturePath = Path.Combine(Path.GetTempPath(), $"check-compose-hardening-{Guid.NewGuid():N}.json");
            File.WriteAllText(fixturePath, fixtureJson);
            try
            {
                var (exitCode, stdOut, stdErr) = RunGuardScript("--config-file", fixturePath);
                return (exitCode, stdOut + stdErr);
            }
            finally
            {
                File.Delete(fixturePath);
            }
        }

        [Fact]
        public static void A_fully_hardened_render_passes()
        {
            var (exitCode, output) = RunAgainstFixture(
                Render($"\"api\": {{{ApiAsUser}}}", $"\"db\": {{{Hardened}, \"cap_add\": [\"CHOWN\"]}}"));

            Assert.True(exitCode == 0, $"expected exit 0 (exit {exitCode}):\n{output}");
        }

        [Fact]
        public static void A_service_without_no_new_privileges_fails_naming_it()
        {
            // Given a render where `engine` has cap_drop ALL but no security_opt
            // When  the guard runs in --config-file mode
            // Then  it exits non-zero naming `engine` and the missing property
            var (exitCode, output) = RunAgainstFixture(
                Render($"\"api\": {{{ApiAsUser}}}", "\"engine\": {\"cap_drop\": [\"ALL\"]}"));

            Assert.True(exitCode == 1
                        && output.Contains("engine lacks security_opt no-new-privileges:true", StringComparison.Ordinal)
                        && !output.Contains("api lacks", StringComparison.Ordinal),
                $"expected failure naming 'engine' only (exit {exitCode}):\n{output}");
        }

        [Fact]
        public static void A_service_without_cap_drop_all_fails_naming_it()
        {
            // Given a render where `icecast` sets no-new-privileges but drops no capabilities
            // When  the guard runs in --config-file mode
            // Then  it exits non-zero naming `icecast` and the missing property
            var (exitCode, output) = RunAgainstFixture(
                Render($"\"api\": {{{ApiAsUser}}}", "\"icecast\": {\"security_opt\": [\"no-new-privileges:true\"]}"));

            Assert.True(exitCode == 1
                        && output.Contains("icecast lacks cap_drop: [ALL]", StringComparison.Ordinal)
                        && !output.Contains("api lacks", StringComparison.Ordinal),
                $"expected failure naming 'icecast' only (exit {exitCode}):\n{output}");
        }

        [Fact]
        public static void A_partial_cap_drop_does_not_count_as_all()
        {
            var (exitCode, output) = RunAgainstFixture(
                """{"services": {"kokoro": {"security_opt": ["no-new-privileges:true"], "cap_drop": ["NET_RAW"]}}}""");

            Assert.True(exitCode == 1 && output.Contains("kokoro lacks cap_drop: [ALL]", StringComparison.Ordinal),
                $"expected failure naming 'kokoro' (exit {exitCode}):\n{output}");
        }

        [Theory]
        [InlineData("")]
        [InlineData("\"user\": \"0:0\"")]
        [InlineData("\"user\": \"root\"")]
        [InlineData("\"user\": \"0\"")]
        public static void An_api_that_runs_as_root_or_names_no_user_fails(string userField)
        {
            var api = userField.Length == 0 ? Hardened : Hardened + ", " + userField;
            var (exitCode, output) = RunAgainstFixture(Render($"\"api\": {{{api}}}"));

            Assert.True(exitCode == 1 && output.Contains("api runs as root", StringComparison.Ordinal),
                $"expected failure naming api as root (exit {exitCode}):\n{output}");
        }

        [Fact]
        public static void Only_api_perms_may_be_root_with_a_cap_add()
        {
            var (okExit, okOutput) = RunAgainstFixture(Render(
                $"\"api\": {{{ApiAsUser}}}",
                $"\"api-perms\": {{{Hardened}, \"user\": \"0:0\", \"cap_add\": [\"CHOWN\"]}}"));
            var (badExit, badOutput) = RunAgainstFixture(Render(
                $"\"api\": {{{ApiAsUser}}}",
                $"\"voice-seed\": {{{Hardened}, \"user\": \"0:0\", \"cap_add\": [\"DAC_OVERRIDE\"]}}"));

            Assert.True(okExit == 0, $"api-perms as root + cap_add should pass (exit {okExit}):\n{okOutput}");
            Assert.True(badExit == 1 && badOutput.Contains("voice-seed runs as root with cap_add", StringComparison.Ordinal),
                $"expected failure naming voice-seed (exit {badExit}):\n{badOutput}");
        }

        [Theory]
        [InlineData("")]
        [InlineData("{}")]
        [InlineData("""{"services":{}}""")]
        public static void A_render_with_no_services_fails_closed(string fixtureJson)
        {
            var (exitCode, output) = RunAgainstFixture(fixtureJson);

            Assert.True(exitCode == 2 && !output.Contains("OK", StringComparison.Ordinal),
                $"expected exit 2 and no OK (exit {exitCode}):\n{output}");
        }
    }
}
