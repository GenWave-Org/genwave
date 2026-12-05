// gh-#1139 — admin-ui/lib/ad-script-length.ts repeats two server numbers for its live warning; a change on
// either side must move both.

using System.Globalization;
using System.Text.RegularExpressions;

namespace GenWave.Ads.Tests.Specs;

public sealed class Gh1139_ClientFloorMirror
{
    static string ClientSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GenWave.sln")))
            dir = dir.Parent;
        return File.ReadAllText(Path.Combine(
            dir?.FullName ?? throw new InvalidOperationException("GenWave.sln not found above the test output"),
            "admin-ui", "lib", "ad-script-length.ts"));
    }

    static double ClientConstant(string name)
    {
        var match = Regex.Match(ClientSource(), $@"export const {name} = ([0-9.]+);");
        Assert.True(match.Success, $"{name} not found in ad-script-length.ts");
        return double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    [Fact]
    public void TheSpeakingRateMatches() =>
        Assert.Equal(AdScriptValidator.CharsPerSecond, ClientConstant("AD_CHARS_PER_SECOND"));

    [Fact]
    public void TheMinimumShareMatches() =>
        Assert.Equal(AdScriptValidator.MinimumReadRatio, ClientConstant("AD_MINIMUM_READ_RATIO"));
}
