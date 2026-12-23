using System.Diagnostics;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// The `docker compose` process plumbing every disposable-container test fixture shares (STORY-484,
/// PLAN T591 review F5; gh-#881): run a command and capture its output (throwing with both streams on
/// a non-zero exit), ask `docker compose port` which host port it assigned a service (gh-#569), pipe a
/// host script into a service's <c>bash -s</c>, and tear a project down with any failure written to
/// stderr — never swallowed. Linked into GenWave.MediaLibrary.Tests too, so <c>DatabaseFixture</c>,
/// <c>MigrateShDatabase</c>, <c>EphemeralStationDatabase</c> and <c>KokoroFixture</c> all run
/// the one copy.
/// </summary>
internal static class ComposeProcess
{
    /// <summary>A compose project name no other run shares: the whole <paramref name="prefix"/>, then
    /// a random part. Never cut the result: a long prefix would lose the random part, and two copies of
    /// one test would share one project (PLAN T843a).</summary>
    public static string ProjectName(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    public static void Compose(string project, string composeFile, params string[] verbAndArgs)
    {
        var args = new List<string> { "compose", "-p", project, "-f", composeFile };
        args.AddRange(verbAndArgs);
        RunCapture("docker", args);
    }

    public static int DiscoverHostPort(string project, string composeFile, string service, int containerPort)
    {
        var output = RunCapture(
            "docker",
            ["compose", "-p", project, "-f", composeFile, "port", service, containerPort.ToString()]).Trim();
        var lastColon = output.LastIndexOf(':');
        if (lastColon < 0 || !int.TryParse(output[(lastColon + 1)..], out var hostPort))
            throw new InvalidOperationException($"could not parse a host port from 'docker compose port' output: '{output}'");
        return hostPort;
    }

    /// <summary><c>down -v</c> for <paramref name="project"/>. Teardown is best-effort — a leftover
    /// project is swept by the next full <c>docker compose down</c> — but a failure is written to
    /// stderr under <paramref name="owner"/>'s name so it shows in test output (gh-#881).</summary>
    public static void TearDown(string project, string composeFile, string owner)
    {
        try
        {
            Compose(project, composeFile, "down", "-v");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"{owner}: 'docker compose -p {project} down -v' failed: {ex.Message}");
        }
    }

    /// <summary>Pipes <paramref name="hostScriptPath"/> to <c>bash -s</c> inside
    /// <paramref name="service"/>: <c>docker compose … exec -T service bash -s &lt; script</c>.</summary>
    public static void RunScriptInService(string project, string composeFile, string service, string hostScriptPath)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var a in new[] { "compose", "-p", project, "-f", composeFile, "exec", "-T", service, "bash", "-s" })
            psi.ArgumentList.Add(a);

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("failed to start docker compose exec");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();

        // Stream the script into bash's stdin, then close so bash sees EOF.
        using (var script = File.OpenRead(hostScriptPath))
            script.CopyTo(p.StandardInput.BaseStream);
        p.StandardInput.Close();

        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException(
                $"Script {hostScriptPath} failed in container (exit {p.ExitCode}):\n{stderr.Result}\n{stdout.Result}");
    }

    public static string RunCapture(string file, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"failed to start {file}");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"{file} {string.Join(' ', args)} failed:\n{stderr.Result}{stdout.Result}");
        return stdout.Result;
    }
}
