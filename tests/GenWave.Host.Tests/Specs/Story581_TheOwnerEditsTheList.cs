// STORY-581 — The owner edits the list, on the running host over Postgres (SPEC F221.12, .14–.16 · PLAN T829)
//
// BDD specification — xUnit. Each fact goes through the booted host's own container: the controller, the editor, the usage counter and the
// rule book, over a real station database.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GenWave.Core.TalkRules;
using GenWave.Host.Tests.Fakes;
using GenWave.Host.Tests.Support;
using GenWave.MediaLibrary.Station;
using GenWave.TalkRules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GenWave.Host.Tests.Specs;

public static class FeatureTheOwnerEditsTheList
{
    // The rules API's Postgres stores, plus the list's own.
    [Trait("Category", "Integration")]
    public abstract class WordsApiOverPostgres : FeatureSwitchARulePerKindOfTalk.RulesApiOverPostgres
    {
        protected override void ConfigureServices(IServiceCollection services)
        {
            base.ConfigureServices(services);
            services.AddTalkWordChangesStore(StationConnectionString);
        }

        protected Task<HttpResponseMessage> RemoveAsync(string entry) =>
            Client.DeleteAsync($"/api/talk-words/{Uri.EscapeDataString(entry)}");

        protected Task<HttpResponseMessage> AddAsync(object body) => Client.PostAsJsonAsync("/api/talk-words", body);

        protected async Task<JsonElement> ListAsync()
        {
            using var body = JsonDocument.Parse(await Client.GetStringAsync("/api/talk-words"));
            return body.RootElement.Clone();
        }
    }

    static async Task<JsonElement> JsonOfAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.Clone();
    }

    static IEnumerable<string?> OnTheList(JsonElement list) =>
        list.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("entry").GetString());

    static TalkSnapshot DjLine(string text) =>
        new(
            TalkKinds.DjLine,
            "LeadIn",
            1,
            new TalkList<TalkLine>([new TalkLine("HOST", text)]),
            new TalkList<TalkSpeaker>([new TalkSpeaker(1, "Flip", TalkList<string>.Empty)]),
            null,
            null,
            new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.FromHours(-6)),
            "America/Edmonton",
            null,
            new TalkStation("GenWave", "friendly"),
            TalkList<TalkRecentLine>.Empty,
            null,
            TalkMemos.Empty);

    // AC1 — the list
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheListIsServed : WordsApiOverPostgres
    {
        JsonElement list;

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync("timeless")).StatusCode);
            await AddAsync(new { entry = "banger" });
            list = await ListAsync();
        }

        [Fact]
        public void ItHoldsTheShippedEntries() =>
            Assert.Equal(
                ShippedTalkWords.Entries.Where(entry => entry != "timeless"),
                list.GetProperty("entries").EnumerateArray()
                    .Where(entry => entry.GetProperty("shipped").GetBoolean())
                    .Select(entry => entry.GetProperty("entry").GetString()));

        [Fact]
        public void ItHoldsTheRemovedEntries() =>
            Assert.Equal(["timeless"], list.GetProperty("removed").EnumerateArray().Select(entry => entry.GetString()));

        [Fact]
        public void ItHoldsTheOwnersEntriesNotMarkedShipped() =>
            Assert.Equal(
                ["banger"],
                list.GetProperty("entries").EnumerateArray()
                    .Where(entry => !entry.GetProperty("shipped").GetBoolean())
                    .Select(entry => entry.GetProperty("entry").GetString()));
    }

    // AC2 — a line is written, "banger" is added, then the next line is written by the real writer with a fake LLM behind it
    [Trait("Category", "Integration")]
    public sealed class ScenarioAWordIsAdded : WordsApiOverPostgres
    {
        const string Line = "Here is Astral Plane, a real banger of a tune.";

        JsonElement added;

        readonly ShadowWeekRig rig = new(replies: ["Here is Astral Plane by Valerie June, a good one for the road.", Line, "Here is Astral Plane by Valerie June, a good one for the road."]);

        protected override void ConfigureServices(IServiceCollection services)
        {
            base.ConfigureServices(services);
            rig.Configure(services);
        }

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
            added = await JsonOfAsync(await AddAsync(new { entry = "banger" }));
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheNextWrittenLineIsFlaggedForIt() =>
            Assert.Contains(
                "banger",
                Assert.Single(rig.Rows[1].Verdicts, verdict => verdict.RuleId == "overused-words").Flag?.Evidence ?? string.Empty,
                StringComparison.Ordinal);

        [Fact]
        public void TheAnswerSaysItWasAdded() =>
            Assert.Equal("added", added.GetProperty("result").GetString());
    }

    // AC4, AC5 — a shipped entry is removed, then put back
    [Trait("Category", "Integration")]
    public sealed class ScenarioRemovedAndPutBack : WordsApiOverPostgres
    {
        [Fact]
        public async Task RemovedItIsOffTheList()
        {
            await RemoveAsync("legendary");

            Assert.DoesNotContain("legendary", OnTheList(await ListAsync()));
        }

        [Fact]
        public async Task PutBackItIsOnTheList()
        {
            await RemoveAsync("legendary");
            await AddAsync(new { entry = "legendary" });

            Assert.Contains("legendary", OnTheList(await ListAsync()));
        }

        [Fact]
        public async Task RemovingAPhraseWithSpacesWorksUrlEncoded() =>
            Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync("get ready to")).StatusCode);
    }

    // AC6 — usage: two aired DJ lines are stored, one holds "banger"
    [Trait("Category", "Integration")]
    public sealed class ScenarioUsage : WordsApiOverPostgres
    {
        JsonElement usage;

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await AppendAsync(Aired(DjLine("What a banger.")));
            await AppendAsync(Aired(DjLine("Here is another one.")));
            usage = await JsonOfAsync(await Client.GetAsync("/api/talk-words/usage?entry=Banger!"));
        }

        static TalkCheckRecord Aired(TalkSnapshot snapshot) =>
            new(null, TalkCheckMode.Rules, "raw", "cleaned", snapshot, TalkList<RuleVerdict>.Empty, null, TalkOutcome.Accepted);

        [Fact]
        public void ItGivesTheCounts() =>
            Assert.Equal(
                (1, 2, 1),
                (usage.GetProperty("linesWithEntry").GetInt32(), usage.GetProperty("linesChecked").GetInt32(), usage.GetProperty("djs").GetInt32()));

        [Fact]
        public void ItGivesAnExample() =>
            Assert.Equal(["What a banger."], usage.GetProperty("examples").EnumerateArray().Select(example => example.GetProperty("said").GetString()));
    }

    // AC7 — a listed entry is added again
    [Trait("Category", "Integration")]
    public sealed class ScenarioAlreadyThere : WordsApiOverPostgres
    {
        HttpResponseMessage? response;

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            response = await AddAsync(new { entry = "Timeless" });
        }

        [Fact]
        public void TheAnswerIs200() => Assert.Equal(HttpStatusCode.OK, response?.StatusCode);

        [Fact]
        public async Task TheBodySaysItWasAlreadyThere() =>
            Assert.Equal("already-there", (await JsonOfAsync(response ?? new HttpResponseMessage())).GetProperty("result").GetString());
    }

    // A word called "usage" is still a word: GET .../usage is the count, DELETE .../usage is a remove
    [Trait("Category", "Integration")]
    public sealed class ScenarioAWordCalledUsage : WordsApiOverPostgres
    {
        [Fact]
        public async Task ItCanBeRemoved()
        {
            await AddAsync(new { entry = "usage" });

            Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync("usage")).StatusCode);
        }

        [Fact]
        public async Task TheCountRouteStillCounts() =>
            Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync("/api/talk-words/usage?entry=usage")).StatusCode);
    }

    // Sad path
    // AC8 — not signed in
    [Trait("Category", "Integration")]
    public sealed class ScenarioNotSignedIn : EngineSettingScenario
    {
        // The base fixture logs in; this scenario never does.
        public override Task InitializeAsync() => Task.CompletedTask;

        [Fact]
        public async Task ReadingTheListIs401() =>
            Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync("/api/talk-words")).StatusCode);

        [Fact]
        public async Task AddingIs401() =>
            Assert.Equal(HttpStatusCode.Unauthorized, (await Client.PostAsJsonAsync("/api/talk-words", new { entry = "banger" })).StatusCode);

        [Fact]
        public async Task RemovingIs401() =>
            Assert.Equal(HttpStatusCode.Unauthorized, (await Client.DeleteAsync("/api/talk-words/timeless")).StatusCode);

        [Fact]
        public async Task UsageIs401() =>
            Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync("/api/talk-words/usage?entry=timeless")).StatusCode);
    }

    // Sad path
    // AC9 — a bad entry
    [Trait("Category", "Integration")]
    public sealed class ScenarioABadEntry : WordsApiOverPostgres
    {
        HttpResponseMessage? response;

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            response = await AddAsync(new { entry = "one two three four five six" });
        }

        [Fact]
        public void TheAnswerIs400() => Assert.Equal(HttpStatusCode.BadRequest, response?.StatusCode);

        [Fact]
        public async Task TheReasonIsPlain() =>
            Assert.Equal("Use 5 words or fewer.", (await JsonOfAsync(response ?? new HttpResponseMessage())).GetProperty("detail").GetString());

        [Fact]
        public async Task NoEntryIs400() =>
            Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(new { })).StatusCode);

        [Fact]
        public async Task ANullEntryIs400() =>
            Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(new { entry = (string?)null })).StatusCode);

        // 300 one-letter words: without the bound the editor would answer "5 words or fewer" instead.
        [Fact]
        public async Task AnEntryTooLongToTidyIsRefusedForItsLength() =>
            Assert.Equal(
                "Keep it to 60 characters or fewer.",
                (await JsonOfAsync(await AddAsync(new { entry = string.Join(' ', Enumerable.Repeat("a", 300)) }))).GetProperty("detail").GetString());

        [Fact]
        public async Task UsageOfNoWordsIs400() =>
            Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync("/api/talk-words/usage?entry=%21%3F")).StatusCode);

        [Fact]
        public async Task UsageWithNoEntryIs400() =>
            Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync("/api/talk-words/usage")).StatusCode);
    }

    // Sad path
    // AC10 — an entry that is not on the list
    [Trait("Category", "Integration")]
    public sealed class ScenarioNotOnTheList : WordsApiOverPostgres
    {
        [Fact]
        public async Task RemovingItIs404() =>
            Assert.Equal(HttpStatusCode.NotFound, (await RemoveAsync("quokka")).StatusCode);
    }

    // Sad path
    // F221.14 — the store cannot be read: an error, never a wrong list
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheStoreIsDown : EngineSettingScenario
    {
        const string Unreachable = "Host=127.0.0.1;Port=1;Username=nobody;Password=nobody;Database=none;Timeout=2";

        // The words store and the check log both point at a database that is not there.
        protected override void ConfigureServices(IServiceCollection services)
        {
            services.AddTalkWordChangesStore(Unreachable);
            services.AddTalkCheckLog(Unreachable, new ConfigurationBuilder().Build());
            services.RemoveAll<IHostedService>();
        }

        [Fact]
        public async Task ReadingTheListIs503() =>
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Client.GetAsync("/api/talk-words")).StatusCode);

        [Fact]
        public async Task AddingIs503() =>
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Client.PostAsJsonAsync("/api/talk-words", new { entry = "banger" })).StatusCode);

        [Fact]
        public async Task RemovingIs503() =>
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Client.DeleteAsync("/api/talk-words/timeless")).StatusCode);

        [Fact]
        public async Task UsageIs503() =>
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Client.GetAsync("/api/talk-words/usage?entry=banger")).StatusCode);

        [Fact]
        public async Task TheTitleSaysWhatFailed() =>
            Assert.StartsWith(
                "Could not add an entry",
                (await JsonOfAsync(await Client.PostAsJsonAsync("/api/talk-words", new { entry = "banger" }))).GetProperty("title").GetString(),
                StringComparison.Ordinal);
    }

    // Sad path
    // A bug is not a database outage: it must not be answered 503
    [Trait("Category", "Integration")]
    public sealed class ScenarioTheStoreHasABug : EngineSettingScenario
    {
        protected override void ConfigureServices(IServiceCollection services) =>
            services.AddSingleton<ITalkWordChanges, BrokenTalkWordChanges>();

        [Fact]
        public async Task ItIsAnswered500() =>
            Assert.Equal(HttpStatusCode.InternalServerError, (await Client.GetAsync("/api/talk-words")).StatusCode);
    }
}
