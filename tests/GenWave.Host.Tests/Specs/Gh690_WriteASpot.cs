// gh-#690 — "Write a spot" on a brief: a new draft, filled in by the same write job as "Write it for me".
//
// Driven over HTTP through the production pipeline against a real ephemeral Postgres. Every hosted service is removed, so
// the job queue (capacity 1) is never drained: the first write stays queued with its stamp, the second finds the queue full.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureWriteASpot
{
    [Collection(WriteASpotCollection.Name)]
    public sealed class ScenarioTheOwnerAsksForASpot(WriteASpotArc arc)
    {
        [Fact]
        public void TheRequestIsAccepted() => Assert.Equal(HttpStatusCode.Accepted, arc.WriteStatus);

        [Fact]
        public void ADraftIsCreatedFromTheBriefStructureIncluded()
        {
            Assert.Equal("draft", arc.SpotState);
            Assert.Equal("Breakfast all day (Sunny). Structure: Cold open, then the deal", arc.SpotBrief);
            Assert.Equal("Cravin's Diner spot", arc.SpotTitle);
            Assert.Equal("llm", arc.SpotSource);
            Assert.Equal(30, arc.SpotSeconds);
            Assert.Null(arc.SpotScript);
        }

        [Fact]
        public void TheWriteJobIsQueuedOnIt() => Assert.Equal("write", arc.SpotJobKind);
    }

    [Collection(WriteASpotCollection.Name)]
    public sealed class ScenarioTheStationIsBusy(WriteASpotArc arc)
    {
        [Fact]
        public void AFullQueueSaysSoAndKeepsTheDraft()
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, arc.BusyStatus);
            Assert.Equal("ad_job_queue_full", arc.BusyType);
            Assert.True(arc.BusyDraftExists);
        }
    }

    [Collection(WriteASpotCollection.Name)]
    public sealed class ScenarioAnUnknownBrief(WriteASpotArc arc)
    {
        [Fact]
        public void IsNotFound() => Assert.Equal(HttpStatusCode.NotFound, arc.UnknownStatus);
    }
}

[CollectionDefinition(Name)]
public sealed class WriteASpotCollection : ICollectionFixture<WriteASpotArc>
{
    public const string Name = "Gh690WriteASpot";
}

public sealed class WriteASpotArc : IAsyncLifetime
{
    public HttpStatusCode WriteStatus { get; private set; }
    public string? SpotState { get; private set; }
    public string? SpotBrief { get; private set; }
    public string? SpotTitle { get; private set; }
    public string? SpotSource { get; private set; }
    public int SpotSeconds { get; private set; }
    public string? SpotScript { get; private set; }
    public string? SpotJobKind { get; private set; }
    public HttpStatusCode BusyStatus { get; private set; }
    public string? BusyType { get; private set; }
    public bool BusyDraftExists { get; private set; }
    public HttpStatusCode UnknownStatus { get; private set; }

    public async Task InitializeAsync()
    {
        await using var database = await Gh690Database.StartAsync();
        await using var factory = new Gh690WebFactory(database);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Gh690WebFactory.Password });
        if (login.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {login.StatusCode}");

        var sponsorId = (await ReadJsonAsync(await client.PostAsJsonAsync("/api/sponsors", new { name = "Cravin's Diner" })))
            .GetProperty("id").GetInt64();
        var briefId = await CreateBriefAsync(client, sponsorId, "Breakfast all day", "Sunny", "Cold open, then the deal");
        var secondBriefId = await CreateBriefAsync(client, sponsorId, "Pie by the slice", null, null);

        var write = await client.PostAsync($"/api/ad-briefs/{briefId}/write-spot", content: null);
        WriteStatus = write.StatusCode;
        var spotId = (await ReadJsonAsync(write)).GetProperty("spotId").GetInt64();
        var spot = await ReadJsonAsync(await client.GetAsync($"/api/ads/{spotId}"));
        SpotState = spot.GetProperty("state").GetString();
        SpotBrief = spot.GetProperty("brief").GetString();
        SpotTitle = spot.GetProperty("title").GetString();
        SpotSource = spot.GetProperty("source").GetString();
        SpotSeconds = spot.GetProperty("spotSeconds").GetInt32();
        SpotScript = spot.GetProperty("script").GetString();
        SpotJobKind = AdSpotJobTestHelpers.JobKind(spot);

        var busy = await client.PostAsync($"/api/ad-briefs/{secondBriefId}/write-spot", content: null);
        BusyStatus = busy.StatusCode;
        var busyBody = await ReadJsonAsync(busy);
        BusyType = busyBody.GetProperty("type").GetString();
        var busySpotId = busyBody.GetProperty("spotId").GetInt64();
        BusyDraftExists = (await client.GetAsync($"/api/ads/{busySpotId}")).StatusCode == HttpStatusCode.OK;

        UnknownStatus = (await client.PostAsync("/api/ad-briefs/999999/write-spot", content: null)).StatusCode;
    }

    static async Task<long> CreateBriefAsync(HttpClient client, long sponsorId, string premise, string? tone, string? structure)
    {
        var response = await client.PostAsJsonAsync("/api/ad-briefs", new { sponsorId, premise, tone, structure });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/ad-briefs unexpectedly returned {response.StatusCode}");
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt64();
    }

    static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

file sealed class Gh690WebFactory(Gh690Database db) : WebApplicationFactory<Program>
{
    public const string Password = "test-password-gh690-write-a-spot";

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
        builder.UseSetting("Ads:JobQueueCapacity", "1");
        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }
}

file sealed class Gh690Database : EphemeralStationDatabase
{
    Gh690Database(string project, string composeFile, string libraryConnectionString, string stationConnectionString)
        : base(project, composeFile, libraryConnectionString, stationConnectionString)
    {
    }

    public static async Task<Gh690Database> StartAsync()
    {
        var (project, composeFile, library, station) = Provision("genwave-gh690");
        var db = new Gh690Database(project, composeFile, library, station);
        await db.WaitForSchemaAsync();
        return db;
    }
}
