// gh-#1196 — Back-announces leave the next song to the intro

using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureNextSongLeftToTheIntro
{
    private static TalkSnapshot Line(string text, string kind = "BackAnnounce", string? title = "Around The Bend", string? album = null) =>
        TalkSnapshots.DjLine(text) with
        {
            SegmentKind = kind,
            Track = new TalkTrack(title, "Pearl Jam", album, null, null),
        };

    private static async Task<string?> NoteAsync(TalkSnapshot snapshot) =>
        (await new NextSongRule().ShapeAsync(snapshot, CancellationToken.None))?.PromptNote;

    private static RuleFlag? Judged(TalkSnapshot snapshot) => new NextSongRule().Judge(snapshot);

    public sealed class ScenarioABackAnnounceIsAskedNotToTeaseTheNextSong
    {
        [Fact]
        public async Task ItGetsOneNote() =>
            Assert.Equal("Don't say what plays next or name another song. The next intro does that.", await NoteAsync(Line("That was Pearl Jam.")));
    }

    public sealed class ScenarioOtherTalkGetsNoNote
    {
        [Fact]
        public async Task ALeadInGetsNone() => Assert.Null(await NoteAsync(Line("Here is Manowar.", "LeadIn")));

        [Fact]
        public async Task AChatGetsNone() => Assert.Null(await NoteAsync(TalkSnapshots.Chat("Hello there.")));
    }

    public sealed class ScenarioABackAnnounceTeasesTheNextSong
    {
        [Theory]
        [InlineData("Next up, we're diving into The White Stripes with 'Seven Nation Army'.")]
        [InlineData("Up next, some high-energy power from Def Leppard.")]
        [InlineData("It's 'Fly Me to the Moon', coming up next.")]
        [InlineData("Next, we dive into Depeche Mode's 'Enjoy The Silence'.")]
        [InlineData("Coming up, a little ditty from The Platters.")]
        public void ItIsFlagged(string text) => Assert.NotNull(Judged(Line(text)));

        [Fact]
        public void TheEvidenceIsTheMatchedPhrase() =>
            Assert.Equal("Up next", Judged(Line("Up next, some high-energy power from Def Leppard."))?.Evidence);

        [Fact]
        public void ASecondAttemptIsStillFlagged() =>
            Assert.NotNull(Judged(Line("Up next, Manowar.") with { Attempt = 2 }));

        [Fact]
        public void AShortTitleDoesNotHideATease() =>
            Assert.NotNull(Judged(Line("Up next, Manowar.", title: "Up")));

        [Fact]
        public void ATitleThatIsATeaseWordDoesNotHideATease() =>
            Assert.NotNull(Judged(Line("That was Next. Up next, Manowar.", title: "Next")));

        [Fact]
        public void ATeaseAfterTheTracksOwnTitleIsStillFlagged() =>
            Assert.NotNull(Judged(Line("That was Coming Up You. Up next, Manowar.", title: "Coming Up You")));

        [Fact]
        public void ATeaseOverlappingTheTracksOwnTitleIsStillFlagged() =>
            Assert.NotNull(Judged(Line("That was Next Up next, Manowar.", title: "Next Up")));

        [Fact]
        public void ATeaseAfterAVersionSuffixedTitleIsStillFlagged() =>
            Assert.NotNull(Judged(Line("That was Coming Up You. Up next, Manowar.", title: "Coming Up You (2016 Remaster)")));

        [Fact]
        public void APreviewIsStillFlagged() =>
            Assert.NotNull(Judged(Line("Up next, Manowar.") with { Preview = true }));
    }

    public sealed class ScenarioNothingTeasesTheNextSong
    {
        [Fact]
        public void ALeadInMayNameTheNextSong() => Assert.Null(Judged(Line("Up next, Manowar.", "LeadIn")));

        [Fact]
        public void ABackAnnounceThatLooksBackIsNotFlagged() =>
            Assert.Null(Judged(Line("That was Pearl Jam, Around The Bend.")));

        [Fact]
        public void TheTracksOwnTitleIsLeftAlone() =>
            Assert.Null(Judged(Line("That was Coming Up You, a good one.", title: "Coming Up You")));

        [Fact]
        public void ABracketedVersionSuffixIsTrimmedFromTheTitle() =>
            Assert.Null(Judged(Line("You just heard The Cars with \"Coming Up You\". That chorus is a classic.", title: "Coming Up You (2016 Remaster)")));

        [Fact]
        public void ADashedVersionSuffixIsTrimmedFromTheTitle() =>
            Assert.Null(Judged(Line("You just heard The Cars with \"Coming Up You\". That chorus is a classic.", title: "Coming Up You - 2016 Remaster")));

        [Fact]
        public void ATitleAfterComingUpDoesNotBridgeTheGap() =>
            Assert.Null(Judged(Line("We're coming up Sunshine the whole way.", title: "Sunshine")));

        [Fact]
        public void TheTracksAlbumIsLeftAlone() =>
            Assert.Null(Judged(Line("That was Coming Up, the album, a good one.", album: "Coming Up")));

        [Fact]
        public void ADayNextWeekdayIsNotFlagged() => Assert.Null(Judged(Line("See you next Wednesday.")));

        [Fact]
        public void AWeekendComingUpIsNotFlagged() => Assert.Null(Judged(Line("The weekend coming up looks great.")));

        [Fact]
        public void AChatIsNotJudged() => Assert.Null(Judged(TalkSnapshots.Chat("Up next, Manowar.")));
    }
}
