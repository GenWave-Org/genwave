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

    [Trait("Category", "Script")]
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

    [Trait("Category", "Script")]
    public static class SadPathRegressions
    {
        const string Hardened = "\"security_opt\": [\"no-new-privileges:true\"], \"cap_drop\": [\"ALL\"]";

        const string WaitsFor = "{\"condition\": \"service_completed_successfully\"}";

        // api must name a non-root user (step 2) and wait for api-perms; every other fixture's api uses this.
        const string ApiAsUser = Hardened + ", \"user\": \"1654:1654\", \"depends_on\": {\"api-perms\": " + WaitsFor + "}";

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

        [Fact]
        public static void Piper_perms_may_be_root_with_a_cap_add_too()
        {
            var (exitCode, output) = RunAgainstFixture(Render(
                $"\"api\": {{{ApiAsUser}}}",
                $"\"piper-perms\": {{{Hardened}, \"user\": \"0:0\", \"cap_add\": [\"CHOWN\"]}}"));

            Assert.True(exitCode == 0, $"piper-perms as root + cap_add should pass (exit {exitCode}):\n{output}");
        }

        [Theory]
        [InlineData("admin_ui")]
        public static void A_service_forced_to_root_in_compose_fails(string service)
        {
            var (exitCode, output) = RunAgainstFixture(Render(
                $"\"api\": {{{ApiAsUser}}}",
                $"\"{service}\": {{{Hardened}, \"user\": \"0\"}}"));

            Assert.True(exitCode == 1 && output.Contains($"{service} is forced to run as root", StringComparison.Ordinal),
                $"expected failure naming {service} (exit {exitCode}):\n{output}");
        }

        [Theory]
        [InlineData("")]
        [InlineData(", \"user\": \"0\"")]
        [InlineData(", \"user\": \"1654:1654\"")]
        public static void A_piper_not_running_as_10002_fails(string user)
        {
            // Given a piper whose user is unset, root, or not the uid piper-perms chowns to (gh-#272)
            // When  the guard runs in --config-file mode
            // Then  it fails: an older USER-less image would run as capability-less root and
            //       could not write its model volume (nightly chaos red 2026-12-05)
            var (exitCode, output) = RunAgainstFixture(Render(
                $"\"api\": {{{ApiAsUser}}}",
                $"\"piper\": {{{Hardened}{user}, \"depends_on\": {{\"piper-perms\": {WaitsFor}}}}}"));

            Assert.True(exitCode == 1 && output.Contains("piper must run as uid 10002", StringComparison.Ordinal),
                $"expected failure naming piper (exit {exitCode}):\n{output}");
        }

        [Theory]
        [InlineData("api", "api-perms", "")]
        [InlineData("api", "api-perms", ", \"depends_on\": {\"db\": {\"condition\": \"service_healthy\"}}")]
        [InlineData("api", "api-perms", ", \"depends_on\": {\"api-perms\": {\"condition\": \"service_started\"}}")]
        [InlineData("piper", "piper-perms", "")]
        public static void A_service_that_does_not_wait_for_its_perms_one_shot_fails(string service, string perms, string dependsOn)
        {
            // Given a render where an overlay's `depends_on: !override` dropped the wait (gh-#272 step 3)
            // When  the guard runs in --config-file mode
            // Then  it exits non-zero naming the service and the one-shot it must wait for
            var subject = service == "api"
                ? $"\"api\": {{{Hardened}, \"user\": \"1654:1654\"{dependsOn}}}"
                : $"\"api\": {{{ApiAsUser}}}, \"{service}\": {{{Hardened}{dependsOn}}}";
            var (exitCode, output) = RunAgainstFixture(Render(subject));

            Assert.True(exitCode == 1 && output.Contains($"{service} does not wait for {perms}", StringComparison.Ordinal),
                $"expected failure naming {service} (exit {exitCode}):\n{output}");
        }

        [Fact]
        public static void A_piper_that_waits_for_piper_perms_passes()
        {
            var (exitCode, output) = RunAgainstFixture(Render(
                $"\"api\": {{{ApiAsUser}}}",
                $"\"piper\": {{{Hardened}, \"user\": \"10002:10002\", \"depends_on\": {{\"piper-perms\": {WaitsFor}}}}}"));

            Assert.True(exitCode == 0, $"expected exit 0 (exit {exitCode}):\n{output}");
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
