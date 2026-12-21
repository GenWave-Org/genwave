// gh-#1199 — "Write a spot" and "Write it for me" are refused while the station can't reach its language model.
//
// Driven over HTTP through the production pipeline against a real ephemeral Postgres, with a settable fake
// IDegradationModeReader. Hard (the station can't reach the model) answers 503 ad_llm_unavailable BEFORE any draft is
// made; Soft and Normal proceed as before; a preview render never needs the model, so it is never refused.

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
using GenWave.Tts;

namespace GenWave.Host.Tests.Specs;

public static class FeatureWriteRefusedWhileLlmDown
{
    [Collection(WriteRefusedCollection.Name)]
    public sealed class ScenarioWriteASpotWhileTheModelIsDown(WriteRefusedArc arc)
    {
        [Fact]
        public void IsRefusedAsServiceUnavailable() => Assert.Equal(HttpStatusCode.ServiceUnavailable, arc.HardWriteSpotStatus);

        [Fact]
        public void SaysTheModelIsUnreachable() => Assert.Equal("ad_llm_unavailable", arc.HardWriteSpotType);

        [Fact]
        public void ExplainsInPlainWords() =>
            Assert.Equal(
                "The station can't use its language model right now, so no draft was made. Check the LLM tile on the dashboard, then try again.",
                arc.HardWriteSpotDetail);

        [Fact]
        public void MakesNoDraft() => Assert.Equal(arc.SpotCountBeforeHard, arc.SpotCountAfterHard);
    }

    [Collection(WriteRefusedCollection.Name)]
    public sealed class ScenarioWriteASpotWhileTheModelIsSlow(WriteRefusedArc arc)
    {
        [Fact]
        public void IsAccepted() => Assert.Equal(HttpStatusCode.Accepted, arc.SoftWriteSpotStatus);
    }

    [Collection(WriteRefusedCollection.Name)]
    public sealed class ScenarioWriteASpotWhileTheModelIsHealthy(WriteRefusedArc arc)
    {
        [Fact]
        public void IsAccepted() => Assert.Equal(HttpStatusCode.Accepted, arc.NormalWriteSpotStatus);
    }

    [Collection(WriteRefusedCollection.Name)]
    public sealed class ScenarioWriteItForMeWhileTheModelIsDown(WriteRefusedArc arc)
    {
        [Fact]
        public void IsRefusedAsServiceUnavailable() => Assert.Equal(HttpStatusCode.ServiceUnavailable, arc.HardWriteStatus);

        [Fact]
        public void SaysTheModelIsUnreachable() => Assert.Equal("ad_llm_unavailable", arc.HardWriteType);

        [Fact]
        public void QueuesNoJob() => Assert.Null(arc.HardWriteJobKind);
    }

    [Collection(WriteRefusedCollection.Name)]
    public sealed class ScenarioWriteItForMeWhileTheModelIsSlow(WriteRefusedArc arc)
    {
        [Fact]
        public void IsAccepted() => Assert.Equal(HttpStatusCode.Accepted, arc.SoftWriteStatus);
    }

    [Collection(WriteRefusedCollection.Name)]
    public sealed class ScenarioWriteItForMeWhileTheModelIsHealthy(WriteRefusedArc arc)
    {
        [Fact]
        public void IsAccepted() => Assert.Equal(HttpStatusCode.Accepted, arc.NormalWriteStatus);
    }

    [Collection(WriteRefusedCollection.Name)]
    public sealed class ScenarioAPreviewWhileTheModelIsDown(WriteRefusedArc arc)
    {
        [Fact]
        public void IsStillAccepted() => Assert.Equal(HttpStatusCode.Accepted, arc.HardPreviewStatus);
    }
}

[CollectionDefinition(Name)]
public sealed class WriteRefusedCollection : ICollectionFixture<WriteRefusedArc>
{
    public const string Name = "Gh1199WriteRefused";
}

public sealed class WriteRefusedArc : IAsyncLifetime
{
    const string Script =
        "ANNOUNCER: Larkspur & Loom Mercantile has a deal so good it's almost illegal.\n" +
        "ANNOUNCER: Call 555-0177 - that's 555-0177 - Larkspur & Loom.";

    public HttpStatusCode HardWriteSpotStatus { get; private set; }
    public string? HardWriteSpotType { get; private set; }
    public string? HardWriteSpotDetail { get; private set; }
    public int SpotCountBeforeHard { get; private set; }
    public int SpotCountAfterHard { get; private set; }
    public HttpStatusCode SoftWriteSpotStatus { get; private set; }
    public HttpStatusCode NormalWriteSpotStatus { get; private set; }
    public HttpStatusCode HardWriteStatus { get; private set; }
    public string? HardWriteType { get; private set; }
    public string? HardWriteJobKind { get; private set; }
    public HttpStatusCode SoftWriteStatus { get; private set; }
    public HttpStatusCode NormalWriteStatus { get; private set; }
    public HttpStatusCode HardPreviewStatus { get; private set; }

    public async Task InitializeAsync()
    {
        await using var database = await Gh1199Database.StartAsync();
        var degradation = new SettableDegradationModeReader();
        await using var factory = new Gh1199WebFactory(database, degradation);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Gh1199WebFactory.Password });
        if (login.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {login.StatusCode}");

        var sponsorId = await AdSpotJobTestHelpers.CreateSponsorAsync(client, "Cravin's Diner");
        var briefId = await CreateBriefAsync(client, sponsorId);
        var hardSpotId = await AdSpotJobTestHelpers.CreateDraftSpotAsync(client, sponsorId, "Hard", "Breakfast all day");
        var softSpotId = await AdSpotJobTestHelpers.CreateDraftSpotAsync(client, sponsorId, "Soft", "Breakfast all day");
        var normalSpotId = await AdSpotJobTestHelpers.CreateDraftSpotAsync(client, sponsorId, "Normal", "Breakfast all day");
        var (previewSpotId, _) = await AdSpotJobTestHelpers.CreateDraftSpotWithScriptAsync(client, sponsorId, "Preview", Script);

        degradation.Mode = DegradationMode.Hard;
        SpotCountBeforeHard = await SpotCountAsync(client);
        var hardWriteSpot = await client.PostAsync($"/api/ad-briefs/{briefId}/write-spot", content: null);
        HardWriteSpotStatus = hardWriteSpot.StatusCode;
        var hardWriteSpotBody = await ReadJsonAsync(hardWriteSpot);
        HardWriteSpotType = hardWriteSpotBody.GetProperty("type").GetString();
        HardWriteSpotDetail = hardWriteSpotBody.GetProperty("detail").GetString();
        SpotCountAfterHard = await SpotCountAsync(client);

        var hardWrite = await AdSpotJobTestHelpers.PostWriteAsync(client, hardSpotId);
        HardWriteStatus = hardWrite.StatusCode;
        HardWriteType = (await ReadJsonAsync(hardWrite)).GetProperty("type").GetString();
        HardWriteJobKind = AdSpotJobTestHelpers.JobKind(await AdSpotJobTestHelpers.GetSpotAsync(client, hardSpotId));

        HardPreviewStatus = (await AdSpotJobTestHelpers.PostPreviewAsync(client, previewSpotId)).StatusCode;

        degradation.Mode = DegradationMode.Soft;
        SoftWriteSpotStatus = (await client.PostAsync($"/api/ad-briefs/{briefId}/write-spot", content: null)).StatusCode;
        SoftWriteStatus = (await AdSpotJobTestHelpers.PostWriteAsync(client, softSpotId)).StatusCode;

        degradation.Mode = DegradationMode.Normal;
        NormalWriteSpotStatus = (await client.PostAsync($"/api/ad-briefs/{briefId}/write-spot", content: null)).StatusCode;
        NormalWriteStatus = (await AdSpotJobTestHelpers.PostWriteAsync(client, normalSpotId)).StatusCode;
    }

    static async Task<long> CreateBriefAsync(HttpClient client, long sponsorId)
    {
        var response = await client.PostAsJsonAsync("/api/ad-briefs", new { sponsorId, premise = "Breakfast all day" });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/ad-briefs unexpectedly returned {response.StatusCode}");
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt64();
    }

    static async Task<int> SpotCountAsync(HttpClient client) =>
        (await ReadJsonAsync(await client.GetAsync("/api/ads"))).GetProperty("total").GetInt32();

    static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

file sealed class SettableDegradationModeReader : IDegradationModeReader
{
    public DegradationMode Mode { get; set; } = DegradationMode.Normal;

    public DegradationMode CurrentMode => Mode;
}

file sealed class Gh1199WebFactory(Gh1199Database db, IDegradationModeReader degradation) : WebApplicationFactory<Program>
{
    public const string Password = "test-password-gh1199-write-refused";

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
        builder.UseSetting("Ads:JobQueueCapacity", "20");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IDegradationModeReader>();
            services.AddSingleton(degradation);
        });
    }
}

file sealed class Gh1199Database : EphemeralStationDatabase
{
    Gh1199Database(string project, string composeFile, string libraryConnectionString, string stationConnectionString)
        : base(project, composeFile, libraryConnectionString, stationConnectionString)
    {
    }

    public static async Task<Gh1199Database> StartAsync()
    {
        var (project, composeFile, library, station) = Provision("genwave-gh1199");
        var db = new Gh1199Database(project, composeFile, library, station);
        await db.WaitForSchemaAsync();
        return db;
    }
}
