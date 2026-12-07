// STORY-575 AC6, AC8, AC9 — The writer fills the opener inputs (SPEC F220.33 · PLAN T812)
//
// Boots the real composition root (Program.cs) in mode rules with the LLM edge scripted to answer a clean line, and writes through
// the production writers. Only the opener history is swapped for a counting fake: writer -> DjLineRulesFlow -> real snapshot source.

namespace GenWave.Host.Tests.Specs;

using GenWave.Core.TalkRules;
using GenWave.Host.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public static class FeatureWriterFillsOpenerInputs
{
    private sealed class FakeOpenerHistory(bool throws = false) : IOpenerHistory
    {
        public static readonly UsualOpeners Usual = new(new TalkList<string>(["oh gang"]), false);
        public static readonly TalkList<string> Recent = new(["hey there"]);

        public int UsualReads { get; private set; }

        public int RecentReads { get; private set; }

        public Task<UsualOpeners?> ReadUsualAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct)
        {
            UsualReads++;
            return throws ? throw new InvalidOperationException("opener store down") : Task.FromResult<UsualOpeners?>(Usual);
        }

        public Task<TalkList<string>?> ReadRecentAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct)
        {
            RecentReads++;
            return Task.FromResult<TalkList<string>?>(Recent);
        }
    }

    const string Clean = "Next up is Astral Plane by Valerie June, a slow burner for the late shift.";

    // AC6 — a DJ line written on the running host
    public sealed class ScenarioADjLine : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(startingMode: "rules", reply: Clean);
        private readonly FakeOpenerHistory history = new();

        protected override void ConfigureServices(IServiceCollection services)
        {
            rig.Configure(services);
            services.RemoveAll<IOpenerHistory>();
            services.AddSingleton<IOpenerHistory>(history);
        }

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteLeadInAsync(Service<IServiceProvider>());
            await rig.WriteLeadInAsync(Service<IServiceProvider>()); // a second line, same DJ, same shift
        }

        [Fact]
        public void ItsStoredSnapshotCarriesTheOpenerInputs() =>
            Assert.All(rig.Rows, row => Assert.Equal(
                new TalkOpeners(FakeOpenerHistory.Usual.Usual, FakeOpenerHistory.Recent, false), row.Snapshot.Openers));

        [Fact]
        public void TheUsualOpenersAreReadOncePerDjPerShift()
        {
            Assert.Equal(2, rig.Rows.Count);
            Assert.Equal(1, history.UsualReads);
            Assert.Equal(2, history.RecentReads);
        }
    }

    // Sad path
    // AC8 — a chat or an ad
    public sealed class ScenarioNotADjLine : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(
            startingMode: "rules", replies: [ShadowWeekRig.ChatReply, ShadowWeekRig.AdSayingTheSponsorsNumber]);
        private readonly FakeOpenerHistory history = new();

        protected override void ConfigureServices(IServiceCollection services)
        {
            rig.Configure(services);
            services.RemoveAll<IOpenerHistory>();
            services.AddSingleton<IOpenerHistory>(history);
        }

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            await rig.WriteChatAsync(Service<IServiceProvider>());
            await rig.WriteAdAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheOpenerInputsAreNull()
        {
            Assert.Equal([TalkKinds.Chat, TalkKinds.Ad], rig.Rows.Select(row => row.Snapshot.Kind));
            Assert.All(rig.Rows, row => Assert.Null(row.Snapshot.Openers));
            Assert.Equal(0, history.UsualReads + history.RecentReads);
        }
    }

    // Sad path
    // AC9 — the opener read throws
    public sealed class ScenarioTheStoreFails : EngineSettingScenario
    {
        readonly ShadowWeekRig rig = new(startingMode: "rules", reply: Clean);
        string aired = string.Empty;

        protected override void ConfigureServices(IServiceCollection services)
        {
            rig.Configure(services);
            services.RemoveAll<IOpenerHistory>();
            services.AddSingleton<IOpenerHistory>(new FakeOpenerHistory(throws: true));
        }

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            aired = await rig.WriteLeadInAsync(Service<IServiceProvider>());
        }

        [Fact]
        public void TheLineIsStillWritten()
        {
            Assert.Equal(Clean, aired);
            Assert.Equal(TalkOutcome.Accepted, Assert.Single(rig.Rows).Outcome);
        }

        [Fact]
        public void TheInputsAreNull() => Assert.Null(Assert.Single(rig.Rows).Snapshot.Openers);

        [Fact]
        public void AWarningIsLogged() => Assert.True(rig.LoggedWarningContaining("Opener history read failed"));
    }
}
