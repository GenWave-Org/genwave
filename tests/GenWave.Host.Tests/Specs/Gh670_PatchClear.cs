// gh-#670 + gh-#725 — a sparse PATCH can clear a field; GET /api/ad-briefs filters by sponsor.
//
// The house answer (PatchClear): `null`/absent still means "leave unchanged"; a body empties a nullable field
// by naming it in `clear`. Driven over HTTP through the production pipeline against a real ephemeral Postgres
// (the Story392 arc idiom).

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

public static class FeaturePatchClear
{
    [Collection(PatchClearCollection.Name)]
    public sealed class ScenarioAClearListEmptiesTheNamedFields(PatchClearArc arc)
    {
        [Fact]
        public void AClearOnlyBodyIsAcceptedNotRefusedAsEmpty() => Assert.Equal(HttpStatusCode.OK, arc.ClearStatus);

        [Fact]
        public void EveryNamedFieldReadsBackEmpty()
        {
            Assert.Equal(JsonValueKind.Null, arc.ClearedBrief);
            Assert.Equal(JsonValueKind.Null, arc.ClearedScript);
            Assert.Equal(JsonValueKind.Null, arc.ClearedBedMediaId);
            Assert.True(arc.ClearedVoicePlan is JsonValueKind.Null || arc.ClearedVoicePlanLength == 0);
        }

        [Fact]
        public void AFieldNotNamedIsLeftAlone() => Assert.Equal(PatchClearArc.Title, arc.ClearedTitle);
    }

    [Collection(PatchClearCollection.Name)]
    public sealed class ScenarioABadClearIsRefusedByName(PatchClearArc arc)
    {
        [Fact]
        public void ARequiredFieldCannotBeCleared()
        {
            Assert.Equal(HttpStatusCode.BadRequest, arc.ClearTitleStatus);
            Assert.Equal("title", arc.ClearTitleField);
        }

        [Fact]
        public void AFieldSetAndClearedInOneEditIsRefused()
        {
            Assert.Equal(HttpStatusCode.BadRequest, arc.SetAndClearStatus);
            Assert.Equal("brief", arc.SetAndClearField);
        }

        [Fact]
        public void ACreateCarryingAClearIsRefused()
        {
            Assert.Equal(HttpStatusCode.BadRequest, arc.CreateWithClearStatus);
            Assert.Equal("clear", arc.CreateWithClearField);
        }

        [Fact]
        public void ARefusedClearWritesNothing() => Assert.Equal(PatchClearArc.Brief, arc.BriefAfterRefusals);
    }

    [Collection(PatchClearCollection.Name)]
    public sealed class ScenarioBriefsFilterBySponsor(PatchClearArc arc)
    {
        [Fact]
        public void TheFilteredListHoldsOnlyThatSponsorsBriefs()
        {
            Assert.Equal(2, arc.FilteredBriefSponsorIds.Count);
            Assert.All(arc.FilteredBriefSponsorIds, id => Assert.Equal(arc.FirstSponsorId, id));
        }

        [Fact]
        public void TheUnfilteredListStillHoldsEveryBrief() => Assert.Equal(3, arc.AllBriefCount);
    }
}

[CollectionDefinition(Name)]
public sealed class PatchClearCollection : ICollectionFixture<PatchClearArc>
{
    public const string Name = "Gh670PatchClear";
}

public sealed class PatchClearArc : IAsyncLifetime
{
    public const string Title = "Clearable spot";
    public const string Brief = "Warm, neighbourly, one joke.";
    const string Script = "ANNOUNCER: Cravin's Diner has a deal so good it's almost illegal.\nANNOUNCER: Call 555-0100 today.";

    public HttpStatusCode ClearStatus { get; private set; }
    public JsonValueKind ClearedBrief { get; private set; }
    public JsonValueKind ClearedScript { get; private set; }
    public JsonValueKind ClearedBedMediaId { get; private set; }
    public JsonValueKind ClearedVoicePlan { get; private set; }
    public int ClearedVoicePlanLength { get; private set; }
    public string? ClearedTitle { get; private set; }

    public HttpStatusCode ClearTitleStatus { get; private set; }
    public string? ClearTitleField { get; private set; }
    public HttpStatusCode SetAndClearStatus { get; private set; }
    public string? SetAndClearField { get; private set; }
    public HttpStatusCode CreateWithClearStatus { get; private set; }
    public string? CreateWithClearField { get; private set; }
    public string? BriefAfterRefusals { get; private set; }

    public long FirstSponsorId { get; private set; }
    public IReadOnlyList<long> FilteredBriefSponsorIds { get; private set; } = [];
    public int AllBriefCount { get; private set; }

    public async Task InitializeAsync()
    {
        await using var database = await Gh670Database.StartAsync();
        var bedId = await AdsWireFixtures.InsertPlayableMediaRowAsync(
            database.LibraryConnectionString, "/test/gh670-bed.flac", "Bed Track", "Bed Artist");

        await using var factory = new Gh670WebFactory(database);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Gh670WebFactory.Password });
        if (login.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {login.StatusCode}");

        FirstSponsorId = await CreateSponsorAsync(client, "Cravin's Diner");
        var secondSponsorId = await CreateSponsorAsync(client, "Widget Bros");

        // ── A full draft, then one PATCH whose body is nothing but a clear list. ──
        var (id, etag) = await CreateSpotAsync(client, FirstSponsorId, bedId);
        var clear = await PatchAsync(client, id, etag, new { clear = new[] { "brief", "script", "voicePlan", "bedMediaId" } });
        ClearStatus = clear.StatusCode;
        var read = await ReadSpotAsync(client, id);
        ClearedBrief = read.GetProperty("brief").ValueKind;
        ClearedScript = read.GetProperty("script").ValueKind;
        ClearedBedMediaId = read.GetProperty("bedMediaId").ValueKind;
        var plan = read.GetProperty("voicePlan");
        ClearedVoicePlan = plan.ValueKind;
        ClearedVoicePlanLength = plan.ValueKind == JsonValueKind.Array ? plan.GetArrayLength() : 0;
        ClearedTitle = read.GetProperty("title").GetString();

        // ── Refusals, each against a fresh full draft; none may write. ──
        var (refusedId, refusedEtag) = await CreateSpotAsync(client, FirstSponsorId, bedId);
        var clearTitle = await PatchAsync(client, refusedId, refusedEtag, new { clear = new[] { "title" } });
        ClearTitleStatus = clearTitle.StatusCode;
        ClearTitleField = await ProblemFieldAsync(clearTitle);
        var setAndClear = await PatchAsync(client, refusedId, refusedEtag, new { brief = "New brief", clear = new[] { "brief" } });
        SetAndClearStatus = setAndClear.StatusCode;
        SetAndClearField = await ProblemFieldAsync(setAndClear);
        BriefAfterRefusals = (await ReadSpotAsync(client, refusedId)).GetProperty("brief").GetString();

        var createWithClear = await client.PostAsJsonAsync("/api/ads", new
        {
            sponsorId = FirstSponsorId, title = Title, script = Script, spotSeconds = 30, clear = new[] { "bedMediaId" },
        });
        CreateWithClearStatus = createWithClear.StatusCode;
        CreateWithClearField = await ProblemFieldAsync(createWithClear);

        // ── gh-#725: two briefs for the first sponsor, one for the second. ──
        await CreateBriefAsync(client, FirstSponsorId, "Spring special");
        await CreateBriefAsync(client, FirstSponsorId, "Late-night menu");
        await CreateBriefAsync(client, secondSponsorId, "Widgets on sale");
        var filtered = await JsonDocument.ParseAsync(
            await (await client.GetAsync($"/api/ad-briefs?sponsorId={FirstSponsorId}")).Content.ReadAsStreamAsync());
        FilteredBriefSponsorIds = filtered.RootElement.EnumerateArray()
            .Select(brief => brief.GetProperty("sponsor").GetProperty("id").GetInt64())
            .ToList();
        var all = await JsonDocument.ParseAsync(await (await client.GetAsync("/api/ad-briefs")).Content.ReadAsStreamAsync());
        AllBriefCount = all.RootElement.GetArrayLength();
    }

    static async Task<(long Id, string Etag)> CreateSpotAsync(HttpClient client, long sponsorId, long bedId)
    {
        var response = await client.PostAsJsonAsync("/api/ads", new
        {
            sponsorId, title = Title, brief = Brief, script = Script, spotSeconds = 30, bedMediaId = bedId,
            voicePlan = new[] { new { tag = "ANNOUNCER", voiceId = "af_heart", pace = 1.0 } },
        });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/ads unexpectedly returned {response.StatusCode}");
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return (body.RootElement.GetProperty("id").GetInt64(), response.Headers.ETag?.Tag ?? "");
    }

    static async Task<HttpResponseMessage> PatchAsync(HttpClient client, long id, string etag, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/ads/{id}") { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return await client.SendAsync(request);
    }

    static async Task<JsonElement> ReadSpotAsync(HttpClient client, long id)
    {
        var body = await JsonDocument.ParseAsync(await (await client.GetAsync($"/api/ads/{id}")).Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    static async Task<string?> ProblemFieldAsync(HttpResponseMessage response)
    {
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.TryGetProperty("field", out var field) ? field.GetString() : null;
    }

    static async Task<long> CreateSponsorAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/sponsors", new { name });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/sponsors({name}) unexpectedly returned {response.StatusCode}");
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.GetProperty("id").GetInt64();
    }

    static async Task CreateBriefAsync(HttpClient client, long sponsorId, string premise)
    {
        var response = await client.PostAsJsonAsync("/api/ad-briefs", new { sponsorId, premise });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/ad-briefs unexpectedly returned {response.StatusCode}");
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

file sealed class Gh670WebFactory(Gh670Database db) : WebApplicationFactory<Program>
{
    public const string Password = "test-password-gh670-patch-clear";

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

file sealed class Gh670Database : EphemeralStationDatabase
{
    Gh670Database(string project, string composeFile, string libraryConnectionString, string stationConnectionString)
        : base(project, composeFile, libraryConnectionString, stationConnectionString)
    {
    }

    public static async Task<Gh670Database> StartAsync()
    {
        var (project, composeFile, library, station) = Provision("genwave-gh670");
        var db = new Gh670Database(project, composeFile, library, station);
        await db.WaitForSchemaAsync();
        return db;
    }
}
