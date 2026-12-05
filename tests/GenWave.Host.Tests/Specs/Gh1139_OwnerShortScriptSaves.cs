// gh-#1139 — an owner's ad script far shorter than its spot still saves (POST /api/ads returns 201), and the wire
// carries scriptShortfall so the ads page can warn. Rides Story467's arc and database (one container, not two).

using System.Text.Json;

namespace GenWave.Host.Tests.Specs;

public static class Gh1139_OwnerShortScriptSaves
{
    /// <summary>The script that aired about 5 s for a 30 s spot: 64 spoken characters, about 4.3 s.</summary>
    public const string OneSentence = "ANNOUNCER: Wire Diner is open late. Come in from the cold and stay a while.";

    /// <summary>240 spoken characters: 16 s, past the 15 s floor.</summary>
    public static readonly string LongEnough = "ANNOUNCER: " + new string('a', 120) + "\nVOICE1: " + new string('b', 120);

    [Collection(Story467Collection.Name)]
    public sealed class ScenarioTheWireCarriesTheShortfall(Story467Arc arc)
    {
        [Fact]
        public void AOneSentenceSpotSavesWithItsReadTime() =>
            Assert.Equal(4.3, arc.OneSentenceShortfall.GetProperty("readSeconds").GetDouble(), 1);

        [Fact]
        public void ItNamesTheLeastItShouldRead() =>
            Assert.Equal(15.0, arc.OneSentenceShortfall.GetProperty("minimumSeconds").GetDouble());

        [Fact]
        public void ALongEnoughSpotCarriesNone() =>
            Assert.Equal(JsonValueKind.Null, arc.LongEnoughShortfall.ValueKind);
    }
}
