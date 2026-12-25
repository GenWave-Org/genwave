// STORY-203 — Docker-socket carve-out is a guarded invariant
//
// BDD specification — xUnit (SPEC F78.2). Drives the real guard script
// (tools/check-compose-socket.sh) via Process — Story181 idiom throughout: real renders
// carry Category=Integration; hand-built --config-file fixtures run in the ordinary suite.
//
// Invariant under guard: across the base, +pinned, +piper-only and +pinned+piper-only renders, any profile combination,
// /var/run/docker.sock is bind-mounted read-only into `alloy` and `dockerproxy` (the second
// carve-out, gh-#148 — its own pins live in Gh148_ComposeStatsSidecar.cs) and into nothing
// else. The guard lands (T48) BEFORE the carve-out exists (T49) — it first passes proving the
// trivial no-socket case.

using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureComposeSocketGuard
{
    // This guard renders compose itself against the real toolchain on the developer's own PATH,
    // not a scratch bin — ScriptProcess still starts the child from its sanitized environment
    // (gh-#776).
    static readonly string RealPath = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";

    static (int ExitCode, string StdOut, string StdErr) RunGuardScript(params string[] args) =>
        ScriptProcess.Run(
            "tools/check-compose-socket.sh", RealPath,
            // gh-#249: the guard's "none:" profile combo renders with no --profile flags and
            // inherits this process's environment — pin the profile set empty so ambient
            // COMPOSE_PROFILES / a dev box's .env can't leak services into that render. The
            // explicit --profile combos are unaffected (flag precedence).
            extraEnv: new Dictionary<string, string> { ["COMPOSE_PROFILES"] = "" },
            args: args);

    [Trait("Category", "Script")]
    public static class ScenarioCurrentConfigPasses
    {
        [Fact]
        [Trait("Category", "Integration")]
        public static void Guard_exits_zero_across_all_profile_combinations()
        {
            // Given the real compose files (the guard renders every file set itself,
            //       with every profile combination — its default mode, like the publish guard)
            // When  the guard runs with no arguments
            // Then  it exits 0: no service beyond alloy touches docker.sock, alloy (once it
            //       exists) mounts it read-only
            var (exitCode, stdOut, stdErr) = RunGuardScript();

            Assert.True(exitCode == 0, $"expected exit 0, got {exitCode}\nstdout:\n{stdOut}\nstderr:\n{stdErr}");
        }
    }

    [Trait("Category", "Script")]
    public static class SadPathRegressions
    {
        const string SocketSource = "/var/run/docker.sock";

        static string FixtureJson(string service, bool readOnly) => $$"""
            {
              "services": {
                "alloy": {
                  "volumes": [
                    {"type": "bind", "source": "{{SocketSource}}", "target": "{{SocketSource}}", "read_only": true}
                  ]
                },
                "{{service}}": {
                  "volumes": [
                    {"type": "bind", "source": "{{SocketSource}}", "target": "{{SocketSource}}"{{(readOnly ? ", \"read_only\": true" : "")}}}
                  ]
                }
              }
            }
            """;

        static (int ExitCode, string Output) RunAgainstFixture(string fixtureJson)
        {
            var fixturePath = Path.Combine(Path.GetTempPath(), $"check-compose-socket-{Guid.NewGuid():N}.json");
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
        public static void Another_service_mounting_the_socket_fails_naming_it()
        {
            // Given a render where `api` also mounts docker.sock (even read-only)
            // When  the guard runs in --config-file mode
            // Then  it exits non-zero naming the offender
            var (exitCode, output) = RunAgainstFixture(FixtureJson("api", readOnly: true));

            Assert.True(exitCode != 0 && output.Contains("api", StringComparison.Ordinal),
                $"expected failure naming 'api' (exit {exitCode}):\n{output}");
        }

        [Fact]
        public static void A_service_mounting_run_docker_sock_fails_naming_it()
        {
            // Given a render where a non-alloy service mounts /run/docker.sock (long syntax) —
            //       the /var/run -> /run symlink target, not the literal /var/run/... string
            // When  the guard runs in --config-file mode
            // Then  it exits non-zero naming the offender — basename matching catches it even
            //       though it never matches "/var/run/docker.sock" verbatim
            const string fixtureJson = """
                {
                  "services": {
                    "api": {
                      "volumes": [
                        {"type": "bind", "source": "/run/docker.sock", "target": "/run/docker.sock"}
                      ]
                    }
                  }
                }
                """;
            var (exitCode, output) = RunAgainstFixture(fixtureJson);

            Assert.True(exitCode != 0 && output.Contains("api", StringComparison.Ordinal),
                $"expected failure naming 'api' (exit {exitCode}):\n{output}");
        }

        [Theory]
        [InlineData("")]
        [InlineData("{}")]
        [InlineData("""{"services":{}}""")]
        public static void A_render_with_no_services_fails_closed(string fixtureJson)
        {
            // Given a render with no services at all (empty file, `{}`, or an empty services map)
            // When  the guard runs in --config-file mode
            // Then  it exits 2 saying so and prints no OK line — nothing checked is never a pass
            var (exitCode, output) = RunAgainstFixture(fixtureJson);

            Assert.True(exitCode == 2 && output.Contains("no services in render", StringComparison.Ordinal)
                        && !output.Contains("OK", StringComparison.Ordinal),
                $"expected exit 2 'no services in render' and no OK (exit {exitCode}):\n{output}");
        }

        [Fact]
        public static void A_writable_alloy_socket_mount_fails()
        {
            // Given a render where alloy's own socket mount lost read_only
            // When  the guard runs in --config-file mode
            // Then  it exits non-zero — the carve-out is ro or it is nothing
            const string fixtureJson = $$"""
                {
                  "services": {
                    "alloy": {
                      "volumes": [
                        {"type": "bind", "source": "{{SocketSource}}", "target": "{{SocketSource}}"}
                      ]
                    }
                  }
                }
                """;
            var (exitCode, output) = RunAgainstFixture(fixtureJson);

            Assert.True(exitCode != 0 && output.Contains("alloy", StringComparison.Ordinal),
                $"expected failure naming 'alloy' (exit {exitCode}):\n{output}");
        }
    }
}
