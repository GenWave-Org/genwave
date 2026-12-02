// gh-#704 — an owner brief can be edited and deleted; a pack brief stays read-only.
//
// Driven over HTTP through the production pipeline against a real ephemeral Postgres (the Story392 arc
// idiom). The pack brief is seeded by SQL, the way a pack install lands it (pack_slug set).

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

public static class FeatureBriefEditDelete
{
    [Collection(BriefEditDeleteCollection.Name)]
    public sealed class ScenarioAnOwnerBriefIsEditable(BriefEditDeleteArc arc)
    {
        [Fact]
        public void AnEditNamingOnlyThePremiseLeavesTheHintsAsTheyWere()
        {
            Assert.Equal(HttpStatusCode.OK, arc.EditStatus);
            Assert.Equal("Fresh angle", arc.EditedPremise);
            Assert.Equal("Warm", arc.EditedTone);
            Assert.Equal("Hook, offer, call", arc.EditedStructure);
        }

        [Fact]
        public void ClearIsTheOnlyWayToEmptyAHint()
        {
            Assert.Equal(HttpStatusCode.OK, arc.ClearEditStatus);
            Assert.Equal("Dry", arc.ClearEditedTone);
            Assert.Null(arc.ClearEditedStructure);
            Assert.Equal("Fresh angle", arc.ClearEditedPremise);
        }

        [Fact]
        public void TheEditReadsBackFromTheList() => Assert.Equal("Fresh angle", arc.ListedPremiseAfterEdit);

        [Fact]
        public void ThePremiseCannotBeCleared()
        {
            Assert.Equal(HttpStatusCode.BadRequest, arc.ClearPremiseStatus);
            Assert.Equal("premise", arc.ClearPremiseField);
        }

        [Fact]
        public void AHintSetAndClearedInOneEditIsRefused()
        {
            Assert.Equal(HttpStatusCode.BadRequest, arc.SetAndClearStatus);
            Assert.Equal("tone", arc.SetAndClearField);
        }

        [Fact]
        public void AnEmptyEditIsRefused() => Assert.Equal(HttpStatusCode.BadRequest, arc.EmptyEditStatus);

        [Fact]
        public void APremiseRepeatingAnotherBriefOfTheSameSponsorIsRefused()
        {
            Assert.Equal(HttpStatusCode.Conflict, arc.DuplicateEditStatus);
            Assert.Equal("duplicate_brief", arc.DuplicateEditType);
        }

        [Fact]
        public void AnUnknownBriefIsNotFound() => Assert.Equal(HttpStatusCode.NotFound, arc.EditUnknownStatus);
    }

    [Collection(BriefEditDeleteCollection.Name)]
    public sealed class ScenarioAnOwnerBriefIsDeletable(BriefEditDeleteArc arc)
    {
        [Fact]
        public void TheDeleteAnswersNoContentAndTheRowIsGone()
        {
            Assert.Equal(HttpStatusCode.NoContent, arc.DeleteStatus);
            Assert.False(arc.DeletedBriefStillListed);
        }

        [Fact]
        public void ASpotDraftedFromItKeepsItsOwnBriefText() => Assert.Equal(BriefEditDeleteArc.SpotBrief, arc.SpotBriefAfterDelete);

        [Fact]
        public void ASecondDeleteIsNotFound() => Assert.Equal(HttpStatusCode.NotFound, arc.SecondDeleteStatus);
    }

    [Collection(BriefEditDeleteCollection.Name)]
    public sealed class ScenarioAPackBriefIsReadOnly(BriefEditDeleteArc arc)
    {
        [Fact]
        public void AnEditIsRefused()
        {
            Assert.Equal(HttpStatusCode.Conflict, arc.PackEditStatus);
            Assert.Equal("pack_brief_read_only", arc.PackEditType);
        }

        [Fact]
        public void ADeleteIsRefused()
        {
            Assert.Equal(HttpStatusCode.Conflict, arc.PackDeleteStatus);
            Assert.Equal("pack_brief_read_only", arc.PackDeleteType);
        }

        [Fact]
        public void AnEditWithTheToggleIsRefusedWhole()
        {
            Assert.Equal(HttpStatusCode.Conflict, arc.PackMixedEditStatus);
            Assert.True(arc.PackEnabledAfterMixedEdit);
        }

        [Fact]
        public void TheToggleAloneStillWorks()
        {
            Assert.Equal(HttpStatusCode.OK, arc.PackToggleStatus);
            Assert.False(arc.PackEnabledAfterToggle);
        }

        [Fact]
        public void TheRefusedWritesChangedNothing() => Assert.Equal(BriefEditDeleteArc.PackPremise, arc.PackPremiseAfter);
    }
}

[CollectionDefinition(Name)]
public sealed class BriefEditDeleteCollection : ICollectionFixture<BriefEditDeleteArc>
{
    public const string Name = "Gh704BriefEditDelete";
}

public sealed class BriefEditDeleteArc : IAsyncLifetime
{
    public const string PackPremise = "A bakery so fresh the bread is still baking.";
    public const string SpotBrief = "Warm, neighbourly, one joke.";
    const string Script = "ANNOUNCER: Cravin's Diner has a deal so good it's almost illegal.\nANNOUNCER: Call 555-0100 today.";

    public HttpStatusCode EditStatus { get; private set; }
    public string? EditedPremise { get; private set; }
    public string? EditedTone { get; private set; }
    public string? EditedStructure { get; private set; }
    public string? ListedPremiseAfterEdit { get; private set; }
    public HttpStatusCode DuplicateEditStatus { get; private set; }
    public string? DuplicateEditType { get; private set; }
    public HttpStatusCode EditUnknownStatus { get; private set; }
    public HttpStatusCode ClearEditStatus { get; private set; }
    public string? ClearEditedPremise { get; private set; }
    public string? ClearEditedTone { get; private set; }
    public string? ClearEditedStructure { get; private set; }
    public HttpStatusCode ClearPremiseStatus { get; private set; }
    public string? ClearPremiseField { get; private set; }
    public HttpStatusCode SetAndClearStatus { get; private set; }
    public string? SetAndClearField { get; private set; }
    public HttpStatusCode EmptyEditStatus { get; private set; }

    public HttpStatusCode DeleteStatus { get; private set; }
    public bool DeletedBriefStillListed { get; private set; }
    public string? SpotBriefAfterDelete { get; private set; }
    public HttpStatusCode SecondDeleteStatus { get; private set; }

    public HttpStatusCode PackEditStatus { get; private set; }
    public string? PackEditType { get; private set; }
    public HttpStatusCode PackDeleteStatus { get; private set; }
    public string? PackDeleteType { get; private set; }
    public string? PackPremiseAfter { get; private set; }
    public HttpStatusCode PackMixedEditStatus { get; private set; }
    public bool PackEnabledAfterMixedEdit { get; private set; }
    public HttpStatusCode PackToggleStatus { get; private set; }
    public bool PackEnabledAfterToggle { get; private set; }

    public async Task InitializeAsync()
    {
        await using var database = await Gh704Database.StartAsync();
        await using var factory = new Gh704WebFactory(database);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Gh704WebFactory.Password });
        if (login.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {login.StatusCode}");

        var sponsorId = await CreateSponsorAsync(client, "Cravin's Diner");

        // ── Edit: one owner brief, plus a second whose premise the edit then tries to repeat. ──
        var editId = await CreateBriefAsync(client, sponsorId, "Old angle", "Warm", "Hook, offer, call");
        await CreateBriefAsync(client, sponsorId, "Taken angle", null, null);
        // Sparse (gh-#670): naming only the premise leaves tone and structure alone; a blank or null is "unchanged".
        var edit = await client.PatchAsJsonAsync($"/api/ad-briefs/{editId}", new { premise = "Fresh angle", tone = "  ", structure = (string?)null });
        EditStatus = edit.StatusCode;
        var edited = await ReadJsonAsync(edit);
        EditedPremise = edited.GetProperty("premise").GetString();
        EditedTone = edited.GetProperty("tone").GetString();
        EditedStructure = edited.GetProperty("structure").GetString();
        ListedPremiseAfterEdit = (await ListAsync(client))
            .Single(brief => brief.GetProperty("id").GetInt64() == editId).GetProperty("premise").GetString();
        var clearEdit = await client.PatchAsJsonAsync($"/api/ad-briefs/{editId}", new { tone = " Dry ", clear = new[] { "structure" } });
        ClearEditStatus = clearEdit.StatusCode;
        var cleared = await ReadJsonAsync(clearEdit);
        ClearEditedPremise = cleared.GetProperty("premise").GetString();
        ClearEditedTone = cleared.GetProperty("tone").GetString();
        ClearEditedStructure = cleared.GetProperty("structure").GetString();
        var clearPremise = await client.PatchAsJsonAsync($"/api/ad-briefs/{editId}", new { clear = new[] { "premise" } });
        ClearPremiseStatus = clearPremise.StatusCode;
        ClearPremiseField = (await ReadJsonAsync(clearPremise)).GetProperty("field").GetString();
        var setAndClear = await client.PatchAsJsonAsync($"/api/ad-briefs/{editId}", new { tone = "Loud", clear = new[] { "tone" } });
        SetAndClearStatus = setAndClear.StatusCode;
        SetAndClearField = (await ReadJsonAsync(setAndClear)).GetProperty("field").GetString();
        EmptyEditStatus = (await client.PatchAsJsonAsync($"/api/ad-briefs/{editId}", new { })).StatusCode;
        var duplicate = await client.PatchAsJsonAsync($"/api/ad-briefs/{editId}", new { premise = "taken ANGLE" });
        DuplicateEditStatus = duplicate.StatusCode;
        DuplicateEditType = (await ReadJsonAsync(duplicate)).GetProperty("type").GetString();
        EditUnknownStatus = (await client.PatchAsJsonAsync("/api/ad-briefs/999999", new { premise = "x" })).StatusCode;

        // ── Delete: a spot drafted with the brief's text keeps that text. ──
        var deleteId = await CreateBriefAsync(client, sponsorId, SpotBrief, null, null);
        var spot = await client.PostAsJsonAsync("/api/ads", new { sponsorId, title = "Kept", brief = SpotBrief, script = Script, spotSeconds = 30 });
        var spotId = (await ReadJsonAsync(spot)).GetProperty("id").GetInt64();
        DeleteStatus = (await client.DeleteAsync($"/api/ad-briefs/{deleteId}")).StatusCode;
        DeletedBriefStillListed = (await ListAsync(client)).Any(brief => brief.GetProperty("id").GetInt64() == deleteId);
        SpotBriefAfterDelete = (await ReadJsonAsync(await client.GetAsync($"/api/ads/{spotId}"))).GetProperty("brief").GetString();
        SecondDeleteStatus = (await client.DeleteAsync($"/api/ad-briefs/{deleteId}")).StatusCode;

        // ── A pack brief, landed the way an install lands it. ──
        long packId;
        await using (var conn = new NpgsqlConnection(database.StationConnectionString))
        {
            await conn.OpenAsync();
            await using var insert = new NpgsqlCommand(
                "insert into station.ad_brief (pack_slug, sponsor_id, premise) values ('gw-test-pack', @sponsorId, @premise) returning id", conn);
            insert.Parameters.AddWithValue("sponsorId", sponsorId);
            insert.Parameters.AddWithValue("premise", PackPremise);
            packId = (long)(await insert.ExecuteScalarAsync() ?? throw new InvalidOperationException("arrange: pack brief insert returned nothing"));
        }
        var packEdit = await client.PatchAsJsonAsync($"/api/ad-briefs/{packId}", new { premise = "Hijacked" });
        PackEditStatus = packEdit.StatusCode;
        PackEditType = (await ReadJsonAsync(packEdit)).GetProperty("type").GetString();
        PackMixedEditStatus = (await client.PatchAsJsonAsync($"/api/ad-briefs/{packId}", new { enabled = false, tone = "Sly" })).StatusCode;
        PackEnabledAfterMixedEdit = (await ListAsync(client))
            .Single(brief => brief.GetProperty("id").GetInt64() == packId).GetProperty("enabled").GetBoolean();
        var packToggle = await client.PatchAsJsonAsync($"/api/ad-briefs/{packId}", new { enabled = false });
        PackToggleStatus = packToggle.StatusCode;
        PackEnabledAfterToggle = (await ReadJsonAsync(packToggle)).GetProperty("enabled").GetBoolean();
        var packDelete = await client.DeleteAsync($"/api/ad-briefs/{packId}");
        PackDeleteStatus = packDelete.StatusCode;
        PackDeleteType = (await ReadJsonAsync(packDelete)).GetProperty("type").GetString();
        PackPremiseAfter = (await ListAsync(client))
            .Single(brief => brief.GetProperty("id").GetInt64() == packId).GetProperty("premise").GetString();
    }

    static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    static async Task<List<JsonElement>> ListAsync(HttpClient client) =>
        (await ReadJsonAsync(await client.GetAsync("/api/ad-briefs"))).EnumerateArray().ToList();

    static async Task<long> CreateSponsorAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/sponsors", new { name });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/sponsors({name}) unexpectedly returned {response.StatusCode}");
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt64();
    }

    static async Task<long> CreateBriefAsync(HttpClient client, long sponsorId, string? premise, string? tone, string? structure)
    {
        var response = await client.PostAsJsonAsync("/api/ad-briefs", new { sponsorId, premise, tone, structure });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/ad-briefs unexpectedly returned {response.StatusCode}");
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt64();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

file sealed class Gh704WebFactory(Gh704Database db) : WebApplicationFactory<Program>
{
    public const string Password = "test-password-gh704-brief-edit";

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

file sealed class Gh704Database : EphemeralStationDatabase
{
    Gh704Database(string project, string composeFile, string libraryConnectionString, string stationConnectionString)
        : base(project, composeFile, libraryConnectionString, stationConnectionString)
    {
    }

    public static async Task<Gh704Database> StartAsync()
    {
        var (project, composeFile, library, station) = Provision("genwave-gh704");
        var db = new Gh704Database(project, composeFile, library, station);
        await db.WaitForSchemaAsync();
        return db;
    }
}
