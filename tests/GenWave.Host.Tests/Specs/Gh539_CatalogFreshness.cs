using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using GenWave.Host.Api;
using GenWave.Host.Catalog;
using GenWave.Host.Tests.Fakes;

namespace GenWave.Host.Tests.Specs;

// gh-#539: the catalog shelf badges an entry "New" for a week after its index `added` date and
// "Updated" for a week after its `updated` date. The host decides, so SSR and hydration agree.
public static class FeatureCatalogFreshness
{
    static readonly DateOnly Today = new(2026, 12, 2);

    public sealed class ScenarioTheBadgeRule
    {
        [Theory]
        [InlineData("2026-12-02", null, "new")]
        [InlineData("2026-11-26", null, "new")]       // 6 days ago: still inside the week
        [InlineData("2026-11-25", null, null)]        // 7 days ago: out
        [InlineData("2026-12-05", null, "new")]       // catalog clock ahead of ours
        [InlineData("2026-01-01", "2026-11-30", "updated")]
        [InlineData("2026-01-01", "2026-11-25", null)]
        [InlineData("2026-11-30", "2026-12-01", "new")] // new wins over updated
        [InlineData(null, null, null)]                // an older index carries no dates
        public void TheBadgeFollowsTheDates(string? added, string? updated, string? expected) =>
            Assert.Equal(expected, CatalogFreshness.Of(Parse(added), Parse(updated), Today));

        static DateOnly? Parse(string? date) => date is null ? null : DateOnly.Parse(date);
    }

    public sealed class ScenarioTheIndexDatesAreDecorative
    {
        const string Sha = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";

        static IReadOnlyList<CatalogEntrySummary> Parse(string addedJson, string updatedJson)
        {
            var index = $$"""
                { "generatedAt": "2026-12-01", "entries": [
                  { "slug": "valid-dj", "audience": "everyone", "added": {{addedJson}}, "updated": {{updatedJson}},
                    "card": { "path": "entries/valid-dj/valid-dj.persona.json", "sha256": "{{Sha}}" },
                    "meta": { "path": "entries/valid-dj/valid-dj.meta.json", "sha256": "{{Sha}}" } } ] }
                """;
            Assert.True(CatalogIndexValidator.TryValidate(
                Encoding.UTF8.GetBytes(index), new Uri("https://catalog.test/repo/"), out var entries, out _));
            return entries!;
        }

        [Fact]
        public void RealDatesAreRead()
        {
            var entry = Assert.Single(Parse("\"2026-11-30\"", "\"2026-12-01\""));
            Assert.Equal(new DateOnly(2026, 11, 30), entry.Added);
            Assert.Equal(new DateOnly(2026, 12, 1), entry.Updated);
        }

        [Theory]
        [InlineData("\"2026-02-30\"")]
        [InlineData("\"2026-12-01T00:00:00Z\"")]
        [InlineData("20261201")]
        [InlineData("null")]
        public void AMalformedDateDegradesToNoneAndTheEntryStillLists(string bad)
        {
            var entry = Assert.Single(Parse(bad, bad));
            Assert.Null(entry.Added);
            Assert.Null(entry.Updated);
        }
    }

    public sealed class ScenarioTheShelfWireCarriesTheBadge
    {
        const string Sha = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";

        [Fact]
        public async Task EachEntryCarriesItsFreshness()
        {
            // The clock is real "now": the login cookie's expiry is stamped from this clock, but HttpClient's cookie
            // jar checks it against the wall clock, so a fixed past date silently logs the client out (time bomb).
            var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            string Day(int daysAgo) => today.AddDays(-daysAgo).ToString("yyyy-MM-dd");
            var index = $$"""
                { "generatedAt": "{{Day(0)}}", "entries": [
                  { "slug": "fresh-dj", "audience": "everyone", "added": "{{Day(1)}}",
                    "card": { "path": "entries/personas/fresh-dj/fresh-dj.persona.json", "sha256": "{{Sha}}" },
                    "meta": { "path": "entries/personas/fresh-dj/fresh-dj.meta.json", "sha256": "{{Sha}}" } },
                  { "slug": "tuned-dj", "audience": "everyone", "added": "{{Day(120)}}", "updated": "{{Day(3)}}",
                    "card": { "path": "entries/personas/tuned-dj/tuned-dj.persona.json", "sha256": "{{Sha}}" },
                    "meta": { "path": "entries/personas/tuned-dj/tuned-dj.meta.json", "sha256": "{{Sha}}" } },
                  { "slug": "old-dj", "audience": "everyone", "added": "{{Day(120)}}",
                    "card": { "path": "entries/personas/old-dj/old-dj.persona.json", "sha256": "{{Sha}}" },
                    "meta": { "path": "entries/personas/old-dj/old-dj.meta.json", "sha256": "{{Sha}}" } } ] }
                """;
            await using var factory = new FreshnessWebFactory(index, clock);
            var client = await FreshnessWebFactory.LoggedInClientAsync(factory);

            var body = await client.GetFromJsonAsync<CatalogIndexResponse>("/api/catalog/index");

            Assert.Equal(
                new Dictionary<string, string?> { ["fresh-dj"] = "new", ["tuned-dj"] = "updated", ["old-dj"] = null },
                body!.Entries!.ToDictionary(e => e.Slug, e => e.Freshness));
        }
    }

    sealed class FreshnessWebFactory(string indexJson, TimeProvider clock) : WebApplicationFactory<Program>
    {
        const string Password = "test-password-gh539";
        const string IndexUrl = "https://catalog.test/repo/index.json";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
            builder.UseSetting("Admin:Password", Password);
            builder.UseSetting("Community:CatalogIndexUrl", IndexUrl);

            var handler = new FakeHttpMessageHandler((request, _) =>
                Task.FromResult(request.RequestUri!.AbsoluteUri == IndexUrl
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(indexJson, Encoding.UTF8, "application/json") }
                    : new HttpResponseMessage(HttpStatusCode.NotFound)));

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new SingleHandlerHttpClientFactory(handler));
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(clock);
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
