using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Host.Api;
using GenWave.Host.Tests.Fakes;
using GenWave.Tts;

namespace GenWave.Host.Tests.Specs;

// gh-#273: the persona page shows, read-only, the system prompt every break of that DJ shares.
public static class FeatureDjPromptView
{
    static readonly DateTime Now = new(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);

    public sealed class ScenarioACardDj
    {
        [Fact]
        public async Task TheSoulAndTheHouseRulesShowAndNoPerBreakLines()
        {
            var store = new FakePersonaStore();
            store.Seed(new Persona(5, "Nova Q", "", "", "", Now, Now));
            store.SeedCard(5, new PersonaCard(
                PersonaCard.CurrentSchemaVersion, "Nova Q", "Tag", "Nova spins late-night synth records.", ["says 'stay tuned'", "hums"],
                new VoiceSpec(Engine: "", VoiceId: "", Pace: 1.0, Language: "en"), 0, [], []));
            await using var factory = new PromptWebFactory(store);
            var client = await PromptWebFactory.LoggedInClientAsync(factory);

            var body = await client.GetFromJsonAsync<PersonaPromptDto>("/api/personas/5/prompt");

            Assert.Equal(DjPromptView.StandingSystemPrompt(
                await store.GetByIdAsync(5, default), await store.GetCardByIdAsync(5, default), 300, null), body!.SystemPrompt);
            Assert.StartsWith("You are a radio DJ writing live station patter - write every word in the voice", body.SystemPrompt);
            Assert.Contains("At most ~", body.SystemPrompt);
            Assert.EndsWith("Nova spins late-night synth records.", body.SystemPrompt);
            Assert.DoesNotContain("stay tuned", body.SystemPrompt); // quirks are per break
            Assert.DoesNotContain("It is ", body.SystemPrompt);     // so is the clock line
            Assert.Equal(2, body.QuirkCount);
        }
    }

    public sealed class ScenarioALegacyDjWithNothingSet
    {
        [Fact]
        public async Task TheNeutralOpeningShows()
        {
            var store = new FakePersonaStore();
            store.Seed(new Persona(6, "Blank", "", "", "", Now, Now));
            await using var factory = new PromptWebFactory(store);
            var client = await PromptWebFactory.LoggedInClientAsync(factory);

            var body = await client.GetFromJsonAsync<PersonaPromptDto>("/api/personas/6/prompt");

            Assert.StartsWith("You are a personality-neutral radio DJ", body!.SystemPrompt);
            Assert.Equal(0, body.QuirkCount);
        }
    }

    public sealed class ScenarioAnUnknownDj
    {
        [Fact]
        public async Task ItIsNotFound()
        {
            await using var factory = new PromptWebFactory(new FakePersonaStore());
            var client = await PromptWebFactory.LoggedInClientAsync(factory);

            var response = await client.GetAsync("/api/personas/99/prompt");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    sealed class NoSoundTags : ISoundTagOfferProvider
    {
        public SoundTagOffer? Current => null;
    }

    sealed class PromptWebFactory(FakePersonaStore store) : WebApplicationFactory<Program>
    {
        const string Password = "test-password-gh273";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
            builder.UseSetting("Admin:Password", Password);
            builder.UseSetting("Llm:MaxCopyChars", "300");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IPersonaStore>();
                services.AddSingleton<IPersonaStore>(store);
                services.RemoveAll<ISoundTagOfferProvider>();
                services.AddSingleton<ISoundTagOfferProvider>(new NoSoundTags());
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
