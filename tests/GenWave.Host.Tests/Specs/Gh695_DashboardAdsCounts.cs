// gh-#695 — the dashboard's Ads tile: GET /api/status carries the ad spot count per working state.
//
// Driven over HTTP through the production pipeline against a real ephemeral Postgres. Spots are created
// through POST /api/ads (they land as drafts) and moved to their other states by SQL (a ready row carries a placeholder media id: the column has no foreign key).

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureDashboardAdsCounts
{
    [Collection(DashboardAdsCountsCollection.Name)]
    public sealed class ScenarioStatusCountsAdSpotsByState(DashboardAdsCountsArc arc)
    {
        [Fact]
        public void AFreshStationCountsZeroEverywhere() =>
            Assert.Equal(new[] { 0, 0, 0, 0, 0 }, arc.Before);

        [Fact]
        public void EachWorkingStateIsCounted() =>
            Assert.Equal(new[] { 3, 1, 1, 2, 1 }, arc.After);

        [Fact]
        public void RetiredSpotsAreLeftOut() => Assert.Equal(9, arc.Created);
    }
}

[CollectionDefinition(Name)]
public sealed class DashboardAdsCountsCollection : ICollectionFixture<DashboardAdsCountsArc>
{
    public const string Name = "Gh695DashboardAdsCounts";
}

public sealed class DashboardAdsCountsArc : IAsyncLifetime
{
    const string Script = "ANNOUNCER: Cravin's Diner has a deal so good it's almost illegal.\nANNOUNCER: Call 555-0100 today.";

    /// <summary>draft, approved, rendering, ready, failed — in that order.</summary>
    public int[] Before { get; private set; } = [];
    public int[] After { get; private set; } = [];
    public int Created { get; private set; }

    public async Task InitializeAsync()
    {
        await using var database = await Gh695Database.StartAsync();
        await using var factory = new Gh695WebFactory(database);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Gh695WebFactory.Password });
        if (login.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {login.StatusCode}");

        Before = await ReadCountsAsync(client);

        var sponsor = await client.PostAsJsonAsync("/api/sponsors", new { name = "Cravin's Diner" });
        var sponsorId = (await ReadJsonAsync(sponsor)).GetProperty("id").GetInt64();
        var ids = new List<long>();
        for (var i = 0; i < 9; i++)
        {
            var spot = await client.PostAsJsonAsync("/api/ads", new { sponsorId, title = $"Spot {i}", script = Script, spotSeconds = 30 });
            if (spot.StatusCode != HttpStatusCode.Created)
                throw new InvalidOperationException($"arrange: POST /api/ads unexpectedly returned {spot.StatusCode}");
            ids.Add((await ReadJsonAsync(spot)).GetProperty("id").GetInt64());
        }
        Created = ids.Count;

        // 3 stay draft; then 1 approved, 1 rendering, 2 ready, 1 failed, 1 retired.
        string[] moves = ["approved", "rendering", "ready", "ready", "failed", "retired"];
        await using (var conn = new NpgsqlConnection(database.StationConnectionString))
        {
            await conn.OpenAsync();
            for (var i = 0; i < moves.Length; i++)
            {
                await using var update = new NpgsqlCommand(
                    """
                    update station.ad_spot
                    set state = @state::station.ad_state,
                        media_id = case when @state = 'ready' then 900000 + id else media_id end,
                        fail_reason = case when @state = 'failed' then 'arrange' else null end
                    where id = @id
                    """, conn);
                update.Parameters.AddWithValue("state", moves[i]);
                update.Parameters.AddWithValue("id", ids[3 + i]);
                await update.ExecuteNonQueryAsync();
            }
        }

        After = await ReadCountsAsync(client);
    }

    static async Task<int[]> ReadCountsAsync(HttpClient client)
    {
        var ads = (await ReadJsonAsync(await client.GetAsync("/api/status"))).GetProperty("ads");
        string[] keys = ["draft", "approved", "rendering", "ready", "failed"];
        return keys.Select(key => ads.GetProperty(key).GetInt32()).ToArray();
    }

    static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

file sealed class Gh695WebFactory(Gh695Database db) : WebApplicationFactory<Program>
{
    public const string Password = "test-password-gh695-ads-tile";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", db.LibraryConnectionString);
        builder.UseSetting("ConnectionStrings:Station", db.StationConnectionString);
        builder.UseSetting("Admin:Password", Password);
        builder.UseSetting("Station:Id", "genwave-1");
        builder.UseSetting("Station:Name", "GWAV 108.8");
        builder.UseSetting("Station:Voice", "af_heart");
        builder.UseSetting("Station:Scope:LibraryIds:0", "1");
        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }
}

file sealed class Gh695Database : EphemeralStationDatabase
{
    Gh695Database(string project, string composeFile, string libraryConnectionString, string stationConnectionString)
        : base(project, composeFile, libraryConnectionString, stationConnectionString)
    {
    }

    public static async Task<Gh695Database> StartAsync()
    {
        var (project, composeFile, library, station) = Provision("genwave-gh695");
        var db = new Gh695Database(project, composeFile, library, station);
        await db.WaitForSchemaAsync();
        return db;
    }
}
