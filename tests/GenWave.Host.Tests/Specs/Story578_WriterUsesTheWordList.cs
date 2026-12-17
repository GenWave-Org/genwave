// STORY-578 AC7, AC14 and STORY-579 AC1–AC5, AC7 — The writers use the list on the running host (SPEC F221.6, .8, .9, .12, .13 · PLAN T821)
//
// BDD specification — xUnit. Each fact goes through the booted host's own container: the real copy writer, chat writer and rule book.

namespace GenWave.Host.Tests.Specs;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Host.Tests.Fakes;
using GenWave.Host.Tests.Support;
using GenWave.Tts;
using Microsoft.Extensions.DependencyInjection;

public static class FeatureWriterUsesTheWordList
{
    // The ShadowWeekRig's RepeatedLine is flagged by repeat-phrases alone: it holds no listed word.
    const string CleanSecondLine = "Here is Astral Plane by Valerie June, a good one for the road.";
    const string Note = "Don't use these words or phrases: quokka.";

    static FakeTalkWordList Quokka() => new(_ => new TalkList<string>(["quokka"]));

    static FakeTalkWordList ChangingEachRead() => new(read => new TalkList<string>(["quokka", $"read{read}"]));

    // STORY-578 AC7 — a DJ line flagged by another rule, written on the running host
    public sealed class ScenarioTheStoredSnapshot : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(replies: [ShadowWeekRig.RepeatedLine, CleanSecondLine], wordList: ChangingEachRead());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void ADjLinesFirstTryCarriesTheList() =>
            Assert.Equal(["quokka", "read1"], rig.Rows[0].Snapshot.ListedWords);

        [Fact]
        public void ItsSecondTryCarriesTheSameList() =>
            Assert.Equal(["quokka", "read1"], rig.Rows[1].Snapshot.ListedWords);
    }

    // STORY-578 AC7 — a chat flagged, then accepted
    public sealed class ScenarioAStoredChat : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(
            hostSaidTheEarlierLine: true,
            replies: [ShadowWeekRig.ChatRepeatingAWholeLine, ShadowWeekRig.ChatReply],
            wordList: ChangingEachRead());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteChatAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void AChatsFirstTryCarriesTheList() =>
            Assert.Equal(["quokka", "read1"], rig.Rows[0].Snapshot.ListedWords);

        [Fact]
        public void ItsSecondTryCarriesTheSameList() =>
            Assert.Equal(["quokka", "read1"], rig.Rows[1].Snapshot.ListedWords);
    }

    // STORY-578 AC7 — a reply that is not a chat is dropped, and its row still carries the list
    public sealed class ScenarioAReplyThatIsNotAChat : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(wordList: ChangingEachRead());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteChatAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void ItsRowStillStoresTheList() =>
            Assert.Equal(["quokka", "read1"], Assert.Single(rig.Rows).Snapshot.ListedWords);
    }

    // STORY-578 AC7 — a DJ line whose clean-up leaves no text
    public sealed class ScenarioALineWithNoUsableText : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(replies: ["   "], wordList: ChangingEachRead());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void ItsRowStillStoresTheList() =>
            Assert.Equal(["quokka", "read1"], rig.Rows[0].Snapshot.ListedWords);
    }

    // STORY-578 AC7 — the switches do not decide whether the row carries the list
    public sealed class ScenarioTheStoredSnapshotWithTheRuleOff : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(replies: [ShadowWeekRig.RepeatedLine, CleanSecondLine], wordList: ChangingEachRead());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await Service<ITalkRuleSwitches>().SetAsync("overused-words", TalkKinds.DjLine, false, CancellationToken.None);
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void ItIsCarriedWithTheRuleOff() =>
            Assert.Equal(["quokka", "read1"], rig.Rows[0].Snapshot.ListedWords);
    }

    // STORY-579 AC1, AC2 — a DJ line flagged only by another rule
    public sealed class ScenarioFlaggedByAnotherRule : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(replies: [ShadowWeekRig.RepeatedLine, CleanSecondLine], wordList: Quokka());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheSecondPromptNamesTheList() => Assert.Contains(Note, rig.UserPrompts[1], StringComparison.Ordinal);

        [Fact]
        public void TheNoteComesAfterTheAsks()
        {
            var ask = Assert.Single(rig.Rows[0].Verdicts, v => v.Flag is not null).Flag?.Ask ?? string.Empty;
            var askAt = rig.UserPrompts[1].IndexOf(ask, StringComparison.Ordinal);
            var noteAt = rig.UserPrompts[1].IndexOf(Note, StringComparison.Ordinal);

            Assert.True(askAt >= 0 && noteAt > askAt, $"ask at {askAt}, note at {noteAt}");
        }
    }

    // STORY-579 AC3 — a flagged chat
    public sealed class ScenarioAFlaggedChat : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(
            hostSaidTheEarlierLine: true,
            replies: [ShadowWeekRig.ChatRepeatingAWholeLine, ShadowWeekRig.ChatReply],
            wordList: Quokka());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteChatAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheSecondPromptNamesTheList() => Assert.Contains(Note, rig.UserPrompts[1], StringComparison.Ordinal);
    }

    // STORY-579 AC3 — the second speaker counts too
    public sealed class ScenarioTheNeighborsCatchphrase : EngineSettingScenario
    {
        static readonly PersonaCard Neighbor = ShadowWeekRig.Card("Tony") with
        {
            QuirkRules = [new QuirkRule("Calls every finale a wombat anthem")],
        };

        readonly ShadowWeekRig rig = new(
            hostSaidTheEarlierLine: true,
            replies: [ShadowWeekRig.ChatRepeatingAWholeLine, ShadowWeekRig.ChatReply],
            wordList: new FakeTalkWordList(_ => new TalkList<string>(["quokka", "wombat"])),
            neighborCard: Neighbor);

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteChatAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void ItIsLeftOutOfTheNote() => Assert.Contains(Note, rig.UserPrompts[1], StringComparison.Ordinal);
    }

    // STORY-578 AC7 — an entry in the second speaker's name does not count
    public sealed class ScenarioTheNeighborsName : EngineSettingScenario
    {
        const string Reply =
            "HOST: Good evening, and welcome to the late shift.\nNEIGHBOR: Evening, the kettle is on.\nHOST: Then the night is in good hands, Tony.";

        readonly ShadowWeekRig rig = new(replies: [Reply], wordList: new FakeTalkWordList(_ => new TalkList<string>(["tony"])));

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteChatAsync(Service<IServiceProvider>());
        }

        // A flagged first try would be re-asked, and the second try airs either way: so ask how many tries there were.
        [Fact]
        public void ItDoesNotCount() => Assert.Equal(1, rig.LlmCalls);
    }

    // STORY-579 AC4 — the first prompt
    public sealed class ScenarioTheFirstPrompt : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(replies: [ShadowWeekRig.RepeatedLine, CleanSecondLine], wordList: Quokka());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
            // The check means nothing unless a prompt can name the list: the second one does.
            Assert.Contains("quokka", rig.UserPrompts[1], StringComparison.Ordinal);
        }

        [Fact]
        public void ItNeverNamesTheList() =>
            Assert.DoesNotContain("quokka", rig.SystemPrompts[0] + "\n" + rig.UserPrompts[0], StringComparison.Ordinal);
    }

    // STORY-579 AC4 — a chat's first prompt
    public sealed class ScenarioTheFirstChatPrompt : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(
            hostSaidTheEarlierLine: true,
            replies: [ShadowWeekRig.ChatRepeatingAWholeLine, ShadowWeekRig.ChatReply],
            wordList: Quokka());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteChatAsync(Service<IServiceProvider>());
            // The check means nothing unless a prompt can name the list: the second one does.
            Assert.Contains("quokka", rig.UserPrompts[1], StringComparison.Ordinal);
        }

        [Fact]
        public void ItNeverNamesTheList() =>
            Assert.DoesNotContain("quokka", rig.SystemPrompts[0] + "\n" + rig.UserPrompts[0], StringComparison.Ordinal);
    }

    // Sad path
    // STORY-579 AC5 — the rule is switched off
    public sealed class ScenarioTheRuleIsOff : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(replies: [ShadowWeekRig.RepeatedLine, CleanSecondLine], wordList: Quokka());

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await Service<ITalkRuleSwitches>().SetAsync("overused-words", TalkKinds.DjLine, false, CancellationToken.None);
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheSecondPromptDoesNotNameTheList() =>
            Assert.DoesNotContain("quokka", rig.UserPrompts[1], StringComparison.Ordinal);
    }

    // Sad path
    // STORY-579 AC7 — the second try still says a listed word
    public sealed class ScenarioAStubbornWord : EngineSettingScenario
    {
        const string First = "Here is Astral Plane, a real quokka of a tune.";
        const string Second = "A quokka of a tune from Valerie June, for the road.";

        readonly ShadowWeekRig rig = new(replies: [First, Second], wordList: Quokka());
        string aired = string.Empty;

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            aired = await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheLineIsAccepted() =>
            Assert.Equal([TalkOutcome.ReAsked, TalkOutcome.Accepted], rig.Rows.Select(r => r.Outcome));

        [Fact]
        public void NoTemplateCopyIsUsed() => Assert.Equal(Second, aired);
    }

    // Sad path
    // STORY-578 AC14 — the list can't be read
    public sealed class ScenarioTheListReadFails : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(
            replies: [CleanSecondLine],
            wordList: new FakeTalkWordList(_ => throw new InvalidOperationException("The word list store is down.")));
        string aired = string.Empty;

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            aired = await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheLineIsStillWritten() => Assert.Equal(CleanSecondLine, aired);

        [Fact]
        public void AWarningIsLogged() => Assert.True(rig.LoggedWarningContaining("overused words"));
    }
}
