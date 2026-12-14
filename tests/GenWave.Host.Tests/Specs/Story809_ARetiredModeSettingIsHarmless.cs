// T809 (STORY-574 AC3) — a station that still carries the retired TalkRules:Mode in its config boots and writes through the rules.
//
// The legacy and shadow writers are gone and so is the setting. A station whose appsettings or environment still say
// TalkRules:Mode=legacy (or shadow) must boot without error, write its talk through the rules flows, and serve no such setting.

namespace GenWave.Host.Tests.Specs;

using System.Net.Http.Json;
using GenWave.Core.TalkRules;
using GenWave.Host.Configuration;
using GenWave.Host.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

public static class FeatureARetiredModeSettingIsHarmless
{
    const string Clean = "Next up is Astral Plane by Valerie June, a slow burner for the late shift.";

    public abstract class StaleModeScenario(string mode) : EngineSettingScenario(
        extraSettings: new Dictionary<string, string> { ["TalkRules:Mode"] = mode })
    {
        readonly ShadowWeekRig rig = new(hostSaidTheEarlierLine: true, replies: [ShadowWeekRig.RepeatedLine, Clean]);
        string aired = string.Empty;
        List<StaleModeSettingRow> settings = [];

        protected override void ConfigureServices(IServiceCollection services) => rig.Configure(services);

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            aired = await rig.WriteLeadInAsync(Service<IServiceProvider>());
            settings = await Client.GetFromJsonAsync<List<StaleModeSettingRow>>("/api/settings") ?? [];
        }

        [Fact]
        public void TheHostBootsAndTheLineAirs() => Assert.Equal(Clean, aired);

        [Fact]
        public void TheRepeatWasReAskedThroughTheRules() =>
            Assert.Equal([TalkOutcome.ReAsked, TalkOutcome.Accepted], rig.Rows.Select(r => r.Outcome));

        [Fact]
        public void EveryRowIsRecordedInRulesMode() =>
            Assert.All(rig.Rows, row => Assert.Equal(TalkCheckMode.Rules, row.Mode));

        [Fact]
        public void TheFirstRowCarriesTheRepeatVerdict() =>
            Assert.NotNull(Assert.Single(rig.Rows[0].Verdicts, v => v.RuleId == "repeat-phrases" && v.SwitchedOn).Flag);

        [Fact]
        public void TheSettingsListNoLongerServesTheMode() =>
            Assert.DoesNotContain(settings, row => row.Key == "TalkRules:Mode");
    }

    public sealed class ScenarioAConfiguredLegacyMode() : StaleModeScenario("legacy");

    public sealed class ScenarioAConfiguredShadowMode() : StaleModeScenario("shadow");

    public sealed class ScenarioTheAllowlist
    {
        [Fact]
        public void HasNoTalkRulesMode() =>
            Assert.False(StationSettingsAllowlist.ByKey.ContainsKey("TalkRules:Mode"));
    }
}

public sealed record StaleModeSettingRow(string Key, string Value);
