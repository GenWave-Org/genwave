// gh-#261 — A DJ has a colour (PLAN task 1)
//
// The card field (additive, byte-stable for an old card, written last) and the DjColors owner: the ten
// tokens, the shape check, the stable slug default and the roster-aware resolver.

using GenWave.Core.Domain;

namespace GenWave.Core.Tests.Specs;

public static class FeatureDjColourCard
{
    const string OldCardJson =
        "{\"schemaVersion\":1,\"name\":\"DJ Nova\",\"tagline\":\"Late-night frequencies.\"," +
        "\"soul\":\"Chases pirate signals.\",\"quirks\":[\"hums between sentences\"]," +
        "\"voice\":{\"engine\":\"kokoro\",\"voiceId\":\"af_heart\",\"pace\":1.05,\"language\":\"en\"}," +
        "\"energyDisposition\":0.4,\"lore\":[],\"corrections\":[]," +
        "\"quirkRules\":[{\"text\":\"hums between sentences\",\"maxPerShift\":1}]," +
        "\"voices\":{\"kokoro\":\"af_heart\"}}";

    static PersonaCard Parse(string json) =>
        PersonaCardSerializer.Deserialize(json) ?? throw new InvalidOperationException("Fixture deserialized to null.");

    public sealed class ScenarioTheCardRoundTrips
    {
        [Fact]
        public void AnOldCardIsByteIdentical() =>
            Assert.Equal(OldCardJson, PersonaCardSerializer.Serialize(Parse(OldCardJson)));

        [Fact]
        public void ColorIsWrittenLast()
        {
            var json = PersonaCardSerializer.Serialize(Parse(OldCardJson) with { Color = "teal" });

            Assert.EndsWith(",\"color\":\"teal\"}", json);
            Assert.Equal("teal", Parse(json).Color);
        }

        [Fact]
        public void ANullColorWritesNoMember() =>
            Assert.DoesNotContain("color", PersonaCardSerializer.Serialize(Parse(OldCardJson) with { Color = null }));
    }

    public sealed class ScenarioThePaletteIsTenFixedTokens
    {
        [Fact]
        public void TheTokensArePinned() =>
            Assert.Equal(
                ["red", "orange", "yellow", "green", "teal", "blue", "indigo", "purple", "pink", "brown"],
                DjColors.Tokens);

        [Theory]
        [InlineData("teal", true)]
        [InlineData("Teal", false)]
        [InlineData("chartreuse", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsKnownIsExact(string? token, bool expected) => Assert.Equal(expected, DjColors.IsKnown(token));

        [Theory]
        [InlineData("teal", true)]
        [InlineData("chartreuse", true)]
        [InlineData("a", true)]
        [InlineData("deep-sea-2", true)]
        [InlineData("abcdefghijklmnopqrstuvwx", true)]
        [InlineData("abcdefghijklmnopqrstuvwxy", false)]
        [InlineData("#ff0000", false)]
        [InlineData("Teal", false)]
        [InlineData("2teal", false)]
        [InlineData("-teal", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsWellFormedMatchesTheShape(string? token, bool expected) =>
            Assert.Equal(expected, DjColors.IsWellFormed(token));
    }

    public sealed class ScenarioTheDefaultIsStable
    {
        [Fact]
        public void TheSameSlugAlwaysGivesTheSameKnownColour()
        {
            Assert.Equal(DjColors.DefaultFor("dj-nova"), DjColors.DefaultFor("dj-nova"));
            Assert.True(DjColors.IsKnown(DjColors.DefaultFor("dj-nova")));
        }

        [Fact]
        public void TheFnvSlotsArePinned()
        {
            // FNV-1a 32-bit of "a" is 0xE40C292C; of "" is 0x811C9DC5. Pinned so a hash change is loud.
            Assert.Equal(DjColors.Tokens[(int)(0xE40C292Cu % 10u)], DjColors.DefaultFor("a"));
            Assert.Equal(DjColors.Tokens[(int)(0x811C9DC5u % 10u)], DjColors.DefaultFor(""));
            Assert.Equal(DjColors.DefaultFor(""), DjColors.DefaultFor(null));
        }
    }

    public sealed class ScenarioTheRosterResolvesDistinctColours
    {
        static (long, string, string?)[] Roster(int count, Func<int, string?>? colorOf = null) =>
            Enumerable.Range(1, count).Select(i => ((long)i, $"dj-{i}", colorOf?.Invoke(i))).ToArray();

        [Fact]
        public void TenUnsetDjsGetTenDistinctColours()
        {
            var resolved = DjColors.Resolve(Roster(10));

            Assert.Equal(10, resolved.Values.Distinct().Count());
        }

        [Fact]
        public void AnExplicitColourIsKeptAndNoOtherDjTakesIt()
        {
            var resolved = DjColors.Resolve(Roster(10, i => i == 10 ? DjColors.DefaultFor("dj-1") : null));

            Assert.Equal(DjColors.DefaultFor("dj-1"), resolved[10]);
            Assert.Equal(10, resolved.Values.Distinct().Count());
        }

        [Fact]
        public void AnUnknownExplicitTokenRendersTheDefaultSlot()
        {
            var resolved = DjColors.Resolve([(1L, "dj-1", "chartreuse")]);

            Assert.Equal(DjColors.DefaultFor("dj-1"), resolved[1]);
        }

        [Fact]
        public void ItDoesNotDependOnTheOrderTheRosterIsGiven()
        {
            var roster = Roster(6);

            Assert.Equal(DjColors.Resolve(roster), DjColors.Resolve(roster.Reverse()));
        }

        [Fact]
        public void MoreThanTenDjsStillEachGetAKnownColour()
        {
            var resolved = DjColors.Resolve(Roster(12));

            Assert.Equal(12, resolved.Count);
            Assert.All(resolved.Values, c => Assert.True(DjColors.IsKnown(c)));
        }
    }
}
