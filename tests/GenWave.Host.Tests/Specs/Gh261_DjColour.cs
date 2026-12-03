// gh-#261 — A DJ has a colour (PLAN tasks 2 and 3)
//
// The import check (PersonaCardColorValidator), the persona PATCH/POST `color` + `clear`, and the
// DTO's stored `color` / roster-aware `displayColor`, through the real routes with a recording
// IPersonaStore fake (no live Postgres). The card map is in
// tests/GenWave.Core.Tests/Specs/Gh261_DjColourCard.cs; the store merge in
// tests/GenWave.MediaLibrary.Tests/Specs/Gh261_DjColourEdit.cs.

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GenWave.Host.Tests.Specs;

public sealed class ColourPersonaStore : IPersonaStore
{
    static Persona Row(long id, string name) => new(id, name, "", "", "", DateTime.UtcNow, DateTime.UtcNow) { Slug = name.ToLowerInvariant().Replace(' ', '-') };

    public List<PersonaDraft> Drafts { get; } = [];
    public IReadOnlyList<Persona> All { get; } = [Row(1, "Anna"), Row(2, "Ben"), Row(3, "Cy")];
    public Dictionary<long, PersonaCard> Cards { get; } = new()
    {
        [1] = Card("Anna", "blue"),
        [2] = Card("Ben", null),
        [3] = Card("Cy", "not-in-this-palette"),
    };

    public static PersonaCard Card(string name, string? color) => new(
        PersonaCard.CurrentSchemaVersion, name, "Tag.", "Soul.", [],
        new VoiceSpec("kokoro", "af_heart", 1.0, "en"), 0.4, [], []) { Color = color };

    public Task<IReadOnlyList<Persona>> GetAllAsync(CancellationToken ct) => Task.FromResult(All);
    public Task<Persona?> GetByIdAsync(long id, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(p => p.Id == id));
    public Task<PersonaWriteResult> CreateAsync(PersonaDraft draft, CancellationToken ct)
    {
        Drafts.Add(draft);
        return Task.FromResult<PersonaWriteResult>(new PersonaWriteResult.Created(All[1]));
    }
    public Task<PersonaWriteResult> UpdateAsync(long id, PersonaDraft draft, CancellationToken ct)
    {
        Drafts.Add(draft);
        return Task.FromResult<PersonaWriteResult>(new PersonaWriteResult.Updated(All[0]));
    }
    public Task<PersonaWriteResult> DeleteAsync(long id, CancellationToken ct) =>
        Task.FromResult<PersonaWriteResult>(new PersonaWriteResult.Deleted());
    public Task<PersonaCard?> GetCardByIdAsync(long id, CancellationToken ct) =>
        Task.FromResult(Cards.GetValueOrDefault(id));
    public Task<long?> GetIdBySlugAsync(string slug, CancellationToken ct) =>
        Task.FromResult<long?>(All.FirstOrDefault(p => p.Slug == slug)?.Id);
    public Task<IReadOnlyDictionary<long, PersonaCard>> GetCardsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<long, PersonaCard>>(Cards);
}

file sealed class ColourImportStore : IPersonaImportStore
{
    public PersonaImportRequest? Last { get; private set; }

    public Task<PersonaImportOutcome> ImportAsync(PersonaImportRequest request, CancellationToken ct)
    {
        Last = request;
        return Task.FromResult<PersonaImportOutcome>(new PersonaImportOutcome.Imported(1, WasCreated: true));
    }
}

file sealed class ColourVoiceLister : ITtsVoiceLister
{
    public Task<IReadOnlyList<string>> ListVoicesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(["af_heart"]);
}

file sealed class EmptyPersonaMemory : IPersonaMemory
{
    public Task<long> RecordAsync(long personaId, string kind, string content, PersonaMemorySource source, CancellationToken ct) =>
        Task.FromResult(0L);
    public Task MarkAiredAsync(long id, CancellationToken ct) => Task.CompletedTask;
    public Task<IReadOnlyList<PersonaMemoryEntry>> RecallAsync(long personaId, RecallSpec spec, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PersonaMemoryEntry>>([]);
    public Task<IReadOnlyList<PersonaMemoryEntry>> ListAsync(long personaId, PersonaMemorySource source, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PersonaMemoryEntry>>([]);
}

file sealed class EmptyPersonaTaste : IPersonaTasteReader
{
    public Task<IReadOnlyList<PersonaTasteEntry>> ListAsync(long personaId, PersonaTasteSource? source, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PersonaTasteEntry>>([]);
}

file sealed class ColourWebFactory : WebApplicationFactory<Program>
{
    internal const string Password = "test-password-x7z";
    internal ColourPersonaStore Store { get; } = new();
    internal ColourImportStore ImportStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
        builder.UseSetting("Admin:Password", Password);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IPersonaStore>();
            services.AddSingleton<IPersonaStore>(Store);
            services.RemoveAll<IPersonaImportStore>();
            services.AddSingleton<IPersonaImportStore>(ImportStore);
            services.RemoveAll<IPersonaMemory>();
            services.AddSingleton<IPersonaMemory, EmptyPersonaMemory>();
            services.RemoveAll<IPersonaTasteReader>();
            services.AddSingleton<IPersonaTasteReader, EmptyPersonaTaste>();
            services.RemoveAll<ITtsVoiceLister>();
            services.AddSingleton<ITtsVoiceLister, ColourVoiceLister>();
        });
    }

    internal async Task<HttpClient> LoggedInClientAsync()
    {
        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Password });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        return client;
    }
}

public static class FeatureDjColour
{
    static string CardJson(string colorMember) =>
        "{\"schemaVersion\":1,\"name\":\"DJ Nova\",\"tagline\":\"Late-night frequencies.\"," +
        "\"soul\":\"Chases pirate signals.\",\"quirks\":[]," +
        "\"voice\":{\"engine\":\"kokoro\",\"voiceId\":\"af_heart\",\"pace\":1.0,\"language\":\"en\"}," +
        $"\"energyDisposition\":0.4,\"lore\":[],\"corrections\":[]{colorMember}}}";

    static async Task<(HttpStatusCode Status, PersonaCard? Imported)> ImportAsync(string cardJson)
    {
        await using var factory = new ColourWebFactory();
        var client = await factory.LoggedInClientAsync();
        var response = await client.PostAsync(
            "/api/personas/dj-nova/import", new StringContent(cardJson, Encoding.UTF8, "application/json"));
        return (response.StatusCode, factory.ImportStore.Last?.Card);
    }

    static async Task<(HttpStatusCode Status, JsonElement Body, ColourPersonaStore Store)> SendAsync(
        HttpMethod method, string url, object body)
    {
        await using var factory = new ColourWebFactory();
        var client = await factory.LoggedInClientAsync();
        var response = await client.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) });
        var text = await response.Content.ReadAsStringAsync();
        var json = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
        return (response.StatusCode, json, factory.Store);
    }

    // ---------------------------------------------------------------------
    // IMPORT
    // ---------------------------------------------------------------------

    public sealed class ScenarioImportKeepsAWellFormedColour
    {
        [Fact]
        public async Task AKnownTokenIsKept()
        {
            var (status, card) = await ImportAsync(CardJson(",\"color\":\"teal\""));

            Assert.Equal(HttpStatusCode.Created, status);
            Assert.Equal("teal", card?.Color);
        }

        [Fact]
        public async Task AWellFormedUnknownTokenIsKeptVerbatim()
        {
            var (status, card) = await ImportAsync(CardJson(",\"color\":\"chartreuse\""));

            Assert.Equal(HttpStatusCode.Created, status);
            Assert.Equal("chartreuse", card?.Color);
        }

        [Fact]
        public async Task ACardWithNoColourImportsWithNone()
        {
            var (status, card) = await ImportAsync(CardJson(""));

            Assert.Equal(HttpStatusCode.Created, status);
            Assert.Null(card?.Color);
        }
    }

    public sealed class ScenarioImportRefusesAMalformedColour
    {
        [Theory]
        [InlineData("\"#ff0000\"")]
        [InlineData("\"Teal\"")]
        [InlineData("\"\"")]
        [InlineData("\"9lives\"")]
        [InlineData("\"abcdefghijklmnopqrstuvwxy\"")]
        public async Task ItIs400(string colorJson)
        {
            var (status, _) = await ImportAsync(CardJson($",\"color\":{colorJson}"));

            Assert.Equal(HttpStatusCode.BadRequest, status);
        }
    }

    public sealed class ScenarioExportCarriesTheColour
    {
        [Fact]
        public async Task TheExportedCardHasIt()
        {
            await using var factory = new ColourWebFactory();
            var client = await factory.LoggedInClientAsync();

            var json = await client.GetStringAsync("/api/personas/anna/export");

            Assert.Contains("\"color\":\"blue\"", json);
        }
    }

    // ---------------------------------------------------------------------
    // PATCH / POST
    // ---------------------------------------------------------------------

    public sealed class ScenarioPatchSetsAColour
    {
        [Fact]
        public async Task TheDraftCarriesIt()
        {
            var (status, _, store) = await SendAsync(HttpMethod.Patch, "/api/personas/1", new { name = "Anna", color = "pink" });

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("pink", store.Drafts.Single().Color);
            Assert.False(store.Drafts.Single().ClearColor);
        }

        [Fact]
        public async Task AnOmittedColourLeavesItUnchanged()
        {
            var (_, _, store) = await SendAsync(HttpMethod.Patch, "/api/personas/1", new { name = "Anna" });

            Assert.Null(store.Drafts.Single().Color);
            Assert.False(store.Drafts.Single().ClearColor);
        }
    }

    public sealed class ScenarioPatchClearsAColour
    {
        [Fact]
        public async Task TheClearListEmptiesIt()
        {
            var (status, _, store) = await SendAsync(
                HttpMethod.Patch, "/api/personas/1", new { name = "Anna", clear = new[] { "color" } });

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.True(store.Drafts.Single().ClearColor);
            Assert.Null(store.Drafts.Single().Color);
        }

        [Fact]
        public async Task SetAndClearInOneEditIs400()
        {
            var (status, _, store) = await SendAsync(
                HttpMethod.Patch, "/api/personas/1", new { name = "Anna", color = "red", clear = new[] { "color" } });

            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Empty(store.Drafts);
        }

        [Fact]
        public async Task AnUnknownClearNameIs400()
        {
            var (status, _, _) = await SendAsync(
                HttpMethod.Patch, "/api/personas/1", new { name = "Anna", clear = new[] { "name" } });

            Assert.Equal(HttpStatusCode.BadRequest, status);
        }
    }

    public sealed class ScenarioAnUnknownTokenIsRefusedOnAWrite
    {
        [Fact]
        public async Task PatchIs400()
        {
            var (status, _, store) = await SendAsync(HttpMethod.Patch, "/api/personas/1", new { name = "Anna", color = "chartreuse" });

            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Empty(store.Drafts);
        }

        [Fact]
        public async Task PostIs400()
        {
            var (status, _, store) = await SendAsync(HttpMethod.Post, "/api/personas", new { name = "Ben", color = "chartreuse" });

            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Empty(store.Drafts);
        }
    }

    public sealed class ScenarioPostTakesAColourButNoClear
    {
        [Fact]
        public async Task AKnownColourIsCreatedWithIt()
        {
            var (status, _, store) = await SendAsync(HttpMethod.Post, "/api/personas", new { name = "Ben", color = "green" });

            Assert.Equal(HttpStatusCode.Created, status);
            Assert.Equal("green", store.Drafts.Single().Color);
        }

        [Fact]
        public async Task AClearListIs400()
        {
            var (status, _, store) = await SendAsync(
                HttpMethod.Post, "/api/personas", new { name = "Ben", clear = new[] { "color" } });

            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Empty(store.Drafts);
        }
    }

    // ---------------------------------------------------------------------
    // DTO
    // ---------------------------------------------------------------------

    public sealed class ScenarioTheListCarriesStoredAndDisplayColours
    {
        static async Task<JsonElement[]> ListAsync()
        {
            await using var factory = new ColourWebFactory();
            var client = await factory.LoggedInClientAsync();
            var json = await client.GetStringAsync("/api/personas");
            return JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
        }

        [Fact]
        public async Task StoredColourIsNullWhenUnset()
        {
            var list = await ListAsync();

            Assert.Equal("blue", list[0].GetProperty("color").GetString());
            Assert.Equal(JsonValueKind.Null, list[1].GetProperty("color").ValueKind);
        }

        [Fact]
        public async Task DisplayColourIsAlwaysSetAndDistinctAcrossTheRoster()
        {
            var list = await ListAsync();

            var display = list.Select(e => e.GetProperty("displayColor").GetString()).ToArray();
            Assert.All(display, c => Assert.True(DjColors.IsKnown(c)));
            Assert.Equal("blue", display[0]);
            Assert.Equal(3, display.Distinct().Count());
        }

        [Fact]
        public async Task AnUnknownStoredTokenIsKeptButDisplaysAKnownColour()
        {
            var list = await ListAsync();

            Assert.Equal("not-in-this-palette", list[2].GetProperty("color").GetString());
            Assert.True(DjColors.IsKnown(list[2].GetProperty("displayColor").GetString()));
        }
    }
}
