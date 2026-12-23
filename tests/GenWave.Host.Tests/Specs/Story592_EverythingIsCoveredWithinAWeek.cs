// STORY-592 — Everything is covered within a week (SPEC F223.15, F223.16 · PLAN T850)
//
// BDD specification — xUnit. Drives tools/mutation/nightly_matrix.sh, the script the scheduled job calls.
// Contract: `nightly_matrix.sh <yyyy-mm-dd>` prints a JSON array of {suite, source, slice, slices}.

using System.Text.Json;
using System.Text.RegularExpressions;
using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureEverythingIsCoveredWithinAWeek
{
    const string Pending = "pending: T850";
    const string HostSource = "src/GenWave.Host";

    static string Workflow => File.ReadAllText(Path.Combine(MutationHarness.Repo, ".github", "workflows", "mutation.yml"));

    static (int ExitCode, string StdOut, string StdErr) Run(string date) =>
        ScriptProcess.Run(Path.Combine(MutationHarness.Repo, "tools", "mutation", "nightly_matrix.sh"), ScriptProcess.MakeBinDir("jq"), null, null, date);

    static IReadOnlyList<(string Suite, string Source, int Slice)> Night(string date)
    {
        using var document = JsonDocument.Parse(Run(date).StdOut);
        return document.RootElement.EnumerateArray().Select(entry =>
            (entry.GetProperty("suite").GetString() ?? "", entry.GetProperty("source").GetString() ?? "", entry.GetProperty("slice").GetInt32())).ToList();
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioOneNight
    {
        readonly IReadOnlyList<(string Suite, string Source, int Slice)> night = Night("2027-01-04");

        [Fact(Skip = Pending)]
        public void EverySingleSlicePairIsInTheList() =>
            Assert.Empty(MutationHarness.Pairs().Where(pair => pair.Slices == 1).Select(pair => (pair.Suite, pair.Source, 1)).Except(night));

        [Fact(Skip = Pending)]
        public void HostAppearsOnce() => Assert.Single(night, entry => entry.Source == HostSource);

        [Fact(Skip = Pending)]
        public void TheSameDateGivesTheSameList() => Assert.Equal(night, Night("2027-01-04"));
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioSevenNightsInARow
    {
        /// <summary>Crosses a month and a year, where counting by day of the month would skip or repeat.</summary>
        readonly IReadOnlyList<int> slices = Enumerable.Range(0, 7)
            .Select(day => new DateOnly(2026, 12, 29).AddDays(day).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
            .Select(date => Night(date).Single(entry => entry.Source == HostSource).Slice)
            .Order().ToList();

        [Fact(Skip = Pending)]
        public void EveryHostSliceRuns() => Assert.Equal(Enumerable.Range(1, 7), slices);
    }

    [Trait("Category", "Script")]
    public sealed class ScenarioTheSchedule
    {
        [Fact(Skip = Pending)]
        public void StartsAfterTheMainNightly() =>
            Assert.InRange(int.Parse(Regex.Match(Workflow, @"cron:\s*[""']\d+ (\d+) \* \* \*[""']").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 4, 23);

        [Fact(Skip = Pending)]
        public void TakesItsListFromTheScript() => Assert.Contains("tools/mutation/nightly_matrix.sh", Workflow, StringComparison.Ordinal);

        [Fact(Skip = Pending)]
        public void KeepsResultsAfterAFailureToo() =>
            Assert.Matches(@"if: always\(\)\n\s+uses: actions/upload-artifact@", Workflow);

        [Fact(Skip = Pending)]
        public void OneFailedPairDoesNotStopTheOthers() => Assert.Contains("fail-fast: false", Workflow, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------
    // SAD PATH
    // ---------------------------------------------------------------------

    [Trait("Category", "Script")]
    public sealed class ScenarioABadDate
    {
        [Fact(Skip = Pending)]
        public void ExitsTwo() => Assert.Equal(2, Run("tomorrow-ish").ExitCode);
    }
}
