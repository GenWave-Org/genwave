// gh-#261 — A DJ's colour on the catalog shelf
//
// The shelf index may carry an optional persona `color` token. The host keeps only a well-formed one, never rejects
// the index over it, and resolves a colour for every persona card: the index's own when this palette knows it,
// else the slug's default (DjColors.DefaultFor). Driven through the real GET /api/catalog/index route, with the
// validator seam checked directly for the "ignored, index not rejected" half.

using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using GenWave.Core.Domain;
using GenWave.Host.Api;
using GenWave.Host.Catalog;
using GenWave.Host.Tests.Fakes;

namespace GenWave.Host.Tests.Specs;

public static class Gh261_DjColourShelf
{
    const string Sha = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";

    static string PersonaEntry(string slug, string? colorJson) =>
        $$"""
        {
          "slug": "{{slug}}",
          "audience": "everyone",
          {{(colorJson is null ? "" : $"\"color\": {colorJson},")}}
          "card": { "path": "entries/{{slug}}/{{slug}}.persona.json", "sha256": "{{Sha}}" },
          "meta": { "path": "entries/{{slug}}/{{slug}}.meta.json", "sha256": "{{Sha}}" }
        }
        """;

    static string Index(params string[] entries) =>
        $$"""{ "generatedAt": "2026-12-03", "entries": [ {{string.Join(",", entries)}} ] }""";

    static IReadOnlyList<CatalogEntrySummary> Validate(string index)
    {
        var ok = CatalogIndexValidator.TryValidate(Encoding.UTF8.GetBytes(index), new Uri("https://catalog.test/repo/"), out var entries, out var reason);
        Assert.True(ok, reason);
        return entries ?? throw new InvalidOperationException("index validated but yielded no entries");
    }

    public sealed class ScenarioTheShelfResolvesAColourPerPersona
    {
        [Fact]
        public async Task AKnownIndexColourIsHonouredAMissingOneGetsTheSlugDefaultAndAMalformedOneIsIgnored()
        {
            // Given an index with an honoured colour, a missing one, a malformed one and a well-formed unknown token,
            var index = Index(
                PersonaEntry("has-colour", "\"teal\""),
                PersonaEntry("no-colour", null),
                PersonaEntry("bad-colour", "\"Not A Token!\""),
                PersonaEntry("future-colour", "\"magenta\""));
            await using var factory = new ShelfFactory(index);
            var client = await ShelfFactory.LoggedInClientAsync(factory);

            // When the shelf is read through the real route,
            var response = await client.GetAsync("/api/catalog/index");

            // Then the index is served (not rejected) and each persona carries its resolved colour.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<CatalogIndexResponse>();
            var colours = body!.Entries!.ToDictionary(e => e.Slug, e => e.Color);
            Assert.Equal("teal", colours["has-colour"]);
            Assert.Equal(DjColors.DefaultFor("no-colour"), colours["no-colour"]);
            Assert.Equal(DjColors.DefaultFor("bad-colour"), colours["bad-colour"]);
            Assert.Equal(DjColors.DefaultFor("future-colour"), colours["future-colour"]);
        }
    }

    public sealed class ScenarioTheValidatorTreatsColourAsDecorative
    {
        [Fact]
        public void AWellFormedTokenIsKept()
        {
            var entry = Assert.Single(Validate(Index(PersonaEntry("has-colour", "\"teal\""))));
            Assert.Equal("teal", entry.Color);
        }

        [Theory]
        [InlineData("\"Not A Token!\"")]
        [InlineData("\"\"")]
        [InlineData("42")]
        [InlineData("[\"teal\"]")]
        [InlineData("null")]
        public void AMalformedColourIsIgnoredAndTheIndexStillLoads(string colorJson)
        {
            var entries = Validate(Index(PersonaEntry("bad-colour", colorJson), PersonaEntry("other", null)));

            Assert.Equal(2, entries.Count);
            Assert.Null(entries.Single(e => e.Slug == "bad-colour").Color);
        }
    }

    sealed class ShelfFactory(string indexJson) : WebApplicationFactory<Program>
    {
        const string Password = "test-password-gh261";
        const string IndexUrl = "https://catalog.test/repo/index.json";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            var handler = new FakeHttpMessageHandler((request, _) =>
                Task.FromResult(request.RequestUri!.AbsoluteUri == IndexUrl
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(indexJson, Encoding.UTF8, "application/json") }
                    : new HttpResponseMessage(HttpStatusCode.NotFound)));

            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
            builder.UseSetting("Admin:Password", Password);
            builder.UseSetting("Community:CatalogIndexUrl", IndexUrl);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new SingleHandlerHttpClientFactory(handler));
            });
        }

        public static async Task<HttpClient> LoggedInClientAsync(WebApplicationFactory<Program> factory)
        {
            var client = factory.CreateClient();
            var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Password });
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            return client;
        }
    }
}
