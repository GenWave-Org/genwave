// gh-#1061 — The Settings page says when a cadence save is heard: the break after the current song
// is already made and queued in the engine, so a save takes effect from the break after that one.
// The count runs from the last fire (and from zero after an api restart), so the help names that too.

using GenWave.Host.Tests.Support;

namespace GenWave.Host.Tests.Specs;

public static class FeatureCadenceHelpSaysWhenItIsHeard
{
    const string WhenHeard = "A change takes effect from the break after the song playing now.";

    public sealed class ScenarioBothCadenceSettingsSayWhenASaveIsHeard
    {
        [Theory]
        [InlineData("Station:Cadence:StationIdEveryNUnits")]
        [InlineData("Station:Ads:EveryNUnits")]
        public void TheHelpTextSaysWhenTheChangeIsHeard(string key) =>
            Assert.Contains(WhenHeard, TestSettingCopy.Real().Help(key), StringComparison.Ordinal);
    }
}
