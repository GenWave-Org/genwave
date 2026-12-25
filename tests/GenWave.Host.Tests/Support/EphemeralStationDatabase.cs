// Extracted from Story345_PaWireProof.cs and Story366_SensorWorksWithAdminOff.cs (T351 review round
// 2, finding 6): both files carried their own verbatim ~115-line "bring up a disposable Postgres via
// the shared db-compose.yaml, discover its OS-assigned host port, wait for the station schema" —
// byte-identical except the compose project-name PREFIX and Story345's own one extra
// ReadAnnouncementSourceAsync query method. A `file`-scoped type genuinely cannot cross files, but a
// normal internal type in the test project's own Support/ folder can (mirrors LlmCompletionsStub.cs's
// and CrosstalkWorkerHarness.cs's own identical precedent). This is that shared home: both spec files
// now consume it via a thin, file-scoped subclass that supplies only its own compose project-name
// prefix (and, for Story345, its one extra query method) — never a second copy of the compose/port/
// wait machinery to keep in sync.

using Npgsql;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Brings up a disposable Postgres (the SAME db-compose.yaml GenWave.MediaLibrary.Tests/DatabaseFixture.cs
/// already uses — the single source of truth: db/01-library.sh + db/06-station-settings-migration.sh,
/// where db/06 mirrors every station-schema migration through db/40's own announcements table, proven
/// by that project's ScenarioMigrationConvergence) rather than a second copy of that compose file. A
/// unique compose project name + an OS-assigned host port per instance (gh-#569/#602's own lesson,
/// mirrored from DatabaseFixture/KokoroFixture) means every caller's own ephemeral Postgres is fully
/// isolated — safe under xUnit's default cross-class/cross-collection parallelization, since no two
/// instances ever share a database.
///
/// <b>Base class, not a sealed reusable type directly.</b> Each caller (<c>TestStationDatabase</c> in
/// Story345_PaWireProof.cs, <c>SensorGateStationDatabase</c> in Story366_SensorWorksWithAdminOff.cs)
/// is a thin <c>file</c>-scoped subclass whose own <c>StartAsync</c> calls <see cref="Provision"/>
/// with its own compose project-name prefix, then its own constructor — a <c>file</c> type cannot
/// itself be the shared base (it cannot cross files), so the shared machinery lives here instead and
/// each caller supplies only what genuinely varies between them.
/// </summary>
internal abstract class EphemeralStationDatabase : IAsyncDisposable
{
    readonly string project;
    readonly string composeFile;
    bool disposed;

    public string LibraryConnectionString { get; }
    public string StationConnectionString { get; }

    protected EphemeralStationDatabase(
        string project, string composeFile, string libraryConnectionString, string stationConnectionString)
    {
        this.project = project;
        this.composeFile = composeFile;
        LibraryConnectionString = libraryConnectionString;
        StationConnectionString = stationConnectionString;
    }

    /// <summary>Compose-up + host-port discovery — everything a subclass's own <c>StartAsync</c>
    /// needs before it can construct itself and call <see cref="WaitForSchemaAsync"/>.
    /// <paramref name="projectPrefix"/> is the one axis callers vary: it names the caller, and the random
    /// part from <see cref="ComposeProcess.ProjectName"/> keeps two runs of one test apart. The compose file
    /// location, the wait, and the port-parsing are identical machinery either way. Synchronous, not
    /// <c>async</c>: every step here is a blocking <c>docker compose</c> process call
    /// (<see cref="ComposeProcess.RunCapture"/>'s own <c>Process.WaitForExit()</c>) — there is no genuine
    /// asynchronous work to await until <see cref="WaitForSchemaAsync"/>'s own connection retries.</summary>
    protected static (string Project, string ComposeFile, string Library, string Station) Provision(string projectPrefix)
    {
        var project = ComposeProcess.ProjectName(projectPrefix);
        var composeFile = LocateComposeFile();
        TestNetwork.Ensure();
        ComposeProcess.Compose(project, composeFile, "up", "-d", "--wait");

        var port = ComposeProcess.DiscoverHostPort(project, composeFile, "testdb", 5432);
        var library = $"Host=localhost;Port={port};Database=genwave;Username=library_svc;Password=libtest;Search Path=library";
        var station = $"Host=localhost;Port={port};Database=genwave;Username=station_svc;Password=stationtest;Search Path=station";

        return (project, composeFile, library, station);
    }

    protected async Task WaitForSchemaAsync()
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                await using var conn = new NpgsqlConnection(StationConnectionString);
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "select 1 from station.settings limit 0";
                await cmd.ExecuteScalarAsync();
                return;
            }
            catch (NpgsqlException)
            {
                await Task.Delay(1000);
            }
        }

        throw new InvalidOperationException("station schema not ready on the ephemeral test database");
    }

    public ValueTask DisposeAsync()
    {
        if (disposed) return ValueTask.CompletedTask;
        disposed = true;
        ComposeProcess.TearDown(project, composeFile, nameof(EphemeralStationDatabase));
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Pipes <paramref name="hostScriptPath"/> to <c>bash -s</c> inside this instance's own
    /// <c>testdb</c> compose service, through the shared <see cref="ComposeProcess"/> (gh-#881), so a
    /// subclass's own spec (Story367_TheStationRemembersEveryAiring.cs, PLAN T354) can run an in-place
    /// migration script — db/41's own one-shot seed step — against THIS instance's Postgres.
    /// </summary>
    public void RunFileInContainer(string hostScriptPath) =>
        ComposeProcess.RunScriptInService(project, composeFile, "testdb", hostScriptPath);

    static string LocateComposeFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GenWave.sln")))
            dir = dir.Parent;
        if (dir is null) throw new InvalidOperationException("repo root (GenWave.sln) not found");
        return Path.Combine(dir.FullName, "tests", "GenWave.MediaLibrary.Tests", "db-compose.yaml");
    }
}
