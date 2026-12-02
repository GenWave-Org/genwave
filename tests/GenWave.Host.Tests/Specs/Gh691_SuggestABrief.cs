// gh-#691 — "Suggest a brief": the station drafts a premise + tone for a sponsor, steering away from its existing briefs.
//
// Driven over HTTP through the production pipeline against a real ephemeral Postgres and a stub completions server. The
// suggestion is never saved: the brief list is unchanged afterwards.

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

public static class FeatureSuggestABrief
{
    [Collection(SuggestABriefCollection.Name)]
    public sealed class ScenarioTheStationSuggestsABrief(SuggestABriefArc arc)
    {
        [Fact]
        public void TheSuggestionCarriesAPremiseAndATone()
        {
            Assert.Equal(HttpStatusCode.OK, arc.SuggestStatus);
            Assert.Equal("Night owls find the griddle still hot at 3 a.m.", arc.SuggestedPremise);
            Assert.Equal("Sleepy and warm", arc.SuggestedTone);
        }

        [Fact]
        public void ThePromptNamesTheSponsorAndItsExistingAngles()
        {
            Assert.Contains("Sponsor: Cravin's Diner", arc.PromptUserContent, StringComparison.Ordinal);
            Assert.Contains("- Breakfast all day", arc.PromptUserContent, StringComparison.Ordinal);
        }

        [Fact]
        public void NothingIsSaved() => Assert.Equal(1, arc.BriefCountAfterSuggest);

        [Fact]
        public void AnUnusableReplyIsABadGateway()
        {
            Assert.Equal(HttpStatusCode.BadGateway, arc.UnusableStatus);
            Assert.Equal("suggestion_failed", arc.UnusableType);
        }

        [Fact]
        public void AMissingSponsorIsRefused()
        {
            Assert.Equal(HttpStatusCode.BadRequest, arc.NoSponsorStatus);
            Assert.Equal(HttpStatusCode.NotFound, arc.UnknownSponsorStatus);
        }

        [Fact]
        public void WithNoLanguageModelTheStationSaysSo()
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, arc.NoModelStatus);
            Assert.Equal("no_language_model", arc.NoModelType);
        }
    }
}

[CollectionDefinition(Name)]
public sealed class SuggestABriefCollection : ICollectionFixture<SuggestABriefArc>
{
    public const string Name = "Gh691SuggestABrief";
}

public sealed class SuggestABriefArc : IAsyncLifetime
{
    public HttpStatusCode SuggestStatus { get; private set; }
    public string? SuggestedPremise { get; private set; }
    public string? SuggestedTone { get; private set; }
    public string PromptUserContent { get; private set; } = "";
    public int BriefCountAfterSuggest { get; private set; }
    public HttpStatusCode UnusableStatus { get; private set; }
    public string? UnusableType { get; private set; }
    public HttpStatusCode NoSponsorStatus { get; private set; }
    public HttpStatusCode UnknownSponsorStatus { get; private set; }
    public HttpStatusCode NoModelStatus { get; private set; }
    public string? NoModelType { get; private set; }

    public async Task InitializeAsync()
    {
        await using var database = await Gh691Database.StartAsync();
        await using var stub = await LlmCompletionsStub.StartAsync();

        long sponsorId;
        await using (var factory = new Gh691WebFactory(database, stub.BaseUri.ToString()))
        {
            var client = await LoggedInClientAsync(factory);
            sponsorId = await CreateSponsorAsync(client, "Cravin's Diner");
            var created = await client.PostAsJsonAsync("/api/ad-briefs", new { sponsorId, premise = "Breakfast all day" });
            if (created.StatusCode != HttpStatusCode.Created)
                throw new InvalidOperationException($"arrange: POST /api/ad-briefs unexpectedly returned {created.StatusCode}");

            stub.QueueReplies(
                "**PREMISE:** Night owls find the griddle still hot at 3 a.m.\nTONE: Sleepy and warm.",
                "Sure! Here's an idea for you.");
            var suggest = await client.PostAsJsonAsync("/api/ad-briefs/suggest", new { sponsorId });
            SuggestStatus = suggest.StatusCode;
            var suggested = await ReadJsonAsync(suggest);
            SuggestedPremise = suggested.GetProperty("premise").GetString();
            SuggestedTone = suggested.GetProperty("tone").GetString();
            PromptUserContent = stub.Requests[^1].UserPrompt;
            BriefCountAfterSuggest = (await ReadJsonAsync(await client.GetAsync("/api/ad-briefs"))).GetArrayLength();

            var unusable = await client.PostAsJsonAsync("/api/ad-briefs/suggest", new { sponsorId });
            UnusableStatus = unusable.StatusCode;
            UnusableType = (await ReadJsonAsync(unusable)).GetProperty("type").GetString();

            NoSponsorStatus = (await client.PostAsJsonAsync("/api/ad-briefs/suggest", new { })).StatusCode;
            UnknownSponsorStatus = (await client.PostAsJsonAsync("/api/ad-briefs/suggest", new { sponsorId = 999999 })).StatusCode;
        }

        await using (var factory = new Gh691WebFactory(database, llmEndpoint: null))
        {
            var client = await LoggedInClientAsync(factory);
            var noModel = await client.PostAsJsonAsync("/api/ad-briefs/suggest", new { sponsorId });
            NoModelStatus = noModel.StatusCode;
            NoModelType = (await ReadJsonAsync(noModel)).GetProperty("type").GetString();
        }
    }

    static async Task<HttpClient> LoggedInClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Gh691WebFactory.Password });
        if (login.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {login.StatusCode}");
        return client;
    }

    static async Task<long> CreateSponsorAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/sponsors", new { name });
        if (response.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"arrange: POST /api/sponsors({name}) unexpectedly returned {response.StatusCode}");
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt64();
    }

    static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

file sealed class Gh691WebFactory(Gh691Database db, string? llmEndpoint) : WebApplicationFactory<Program>
{
    public const string Password = "test-password-gh691-suggest-brief";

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
        if (llmEndpoint is not null)
        {
            builder.UseSetting("Llm:Endpoint", llmEndpoint);
            builder.UseSetting("Llm:Model", "test-model");
        }
        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }
}

file sealed class Gh691Database : EphemeralStationDatabase
{
    Gh691Database(string project, string composeFile, string libraryConnectionString, string stationConnectionString)
        : base(project, composeFile, libraryConnectionString, stationConnectionString)
    {
    }

    public static async Task<Gh691Database> StartAsync()
    {
        var (project, composeFile, library, station) = Provision("genwave-gh691");
        var db = new Gh691Database(project, composeFile, library, station);
        await db.WaitForSchemaAsync();
        return db;
    }
}
