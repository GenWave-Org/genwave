// STORY-578 — A line with an overused word is asked again (SPEC F221.1–.7, .11, .13 · PLAN T817, T819)
//
// BDD specification — xUnit. Pending: each fact is activated by the task its Skip names.

using System.Text.Json.Nodes;
using GenWave.Core;
using GenWave.Core.TalkRules;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureOverusedWords
{
    private static readonly TalkList<string> Words = new(["timeless", "legendary", "journey", "symphony", "in for a treat"]);

    private static TalkSnapshot Dj(string line, TalkList<string>? words = null) =>
        TalkSnapshots.DjLine(line) with { ListedWords = words ?? Words };

    private static TalkSnapshot Chat(params string[] lines) =>
        TalkSnapshots.Chat(lines) with
        {
            ListedWords = Words,
            Speakers = new TalkList<TalkSpeaker>(
            [
                new TalkSpeaker(1, "Flip", TalkList<string>.Empty),
                new TalkSpeaker(2, "Sal", TalkList<string>.Empty),
            ]),
            Chat = new TalkChatFields(60, 200, 15, 1, 2, TalkList<int>.Empty),
        };

    private static TalkSnapshot ChatWithCatchphrase(string host, string neighbor) =>
        Chat(host, neighbor) with
        {
            Speakers = new TalkList<TalkSpeaker>(
            [
                new TalkSpeaker(1, "Flip", new TalkList<string>(["Legendary!"])),
                new TalkSpeaker(2, "Sal", TalkList<string>.Empty),
            ]),
        };

    private static RuleFlag? Judge(TalkSnapshot snapshot) => new OverusedWordsRule().Judge(snapshot);

    private static TalkSnapshot WithTrack(TalkTrack track, string line = "What a journey.") => Dj(line) with { Track = track };

    // AC1 — a DJ's first try says "a timeless song"
    public sealed class ScenarioAListedWord
    {
        [Fact]
        public void TheLineIsFlagged() => Assert.NotNull(Judge(Dj("What a timeless song.")));

        [Fact]
        public void TheAskNamesTheWord() => Assert.Equal("Write it without \"timeless\".", Judge(Dj("What a timeless song."))?.Ask);

        [Fact]
        public void TheEvidenceIsTheWord() => Assert.Equal("timeless", Judge(Dj("What a timeless song."))?.Evidence);
    }

    // AC2 — a line holds two listed entries
    public sealed class ScenarioTwoListedEntries
    {
        [Fact]
        public void TheAskNamesTheFirst() => Assert.Contains("\"timeless\"", Judge(Dj("A timeless, legendary song."))?.Ask, StringComparison.Ordinal);

        [Fact]
        public void TheAskNamesTheSecond() => Assert.Contains("\"legendary\"", Judge(Dj("A timeless, legendary song."))?.Ask, StringComparison.Ordinal);
    }

    // AC3 — "You're in for a treat!"
    public sealed class ScenarioAListedPhrase
    {
        [Fact]
        public void TheLineIsFlagged() => Assert.NotNull(Judge(Dj("You're in for a treat!")));
    }

    // AC4 — "Timeless!"
    public sealed class ScenarioCaseAndPunctuation
    {
        [Fact]
        public void TheLineIsFlagged() => Assert.NotNull(Judge(Dj("Timeless!")));
    }

    // AC5 — one line of a first-try chat has a listed word
    public sealed class ScenarioAChat
    {
        [Fact]
        public void TheChatIsFlagged() => Assert.NotNull(Judge(Chat("Morning, Sal.", "A legendary start.")));
    }

    // AC6 — what the rule covers
    public sealed class ScenarioTheRuleIsListed
    {
        [Fact]
        public void ItCoversDjLinesAndChatsOnly() => Assert.Equal(TalkKinds.DjLine | TalkKinds.Chat, new OverusedWordsRule().CanCover);

        [Fact]
        public void ItIsOnByDefaultForBoth() => Assert.Equal(TalkKinds.DjLine | TalkKinds.Chat, new OverusedWordsRule().OnByDefault);
    }

    // F221.11 — the shipped list
    public sealed class ScenarioTheShippedList
    {
        [Fact]
        public void ItHoldsTheEighteenEntries() => Assert.Equal(
            [
                "timeless", "legendary", "iconic", "embrace", "embracing", "unleash", "unleashed", "unforgettable",
                "captivating", "enchanting", "vibrant", "symphony", "tapestry", "bustling", "journey",
                "in for a treat", "get ready to", "get ready for",
            ],
            ShippedTalkWords.Entries);

        [Fact]
        public void EveryEntryIsAlreadyTidied() =>
            Assert.All(ShippedTalkWords.Entries, entry => Assert.Equal(string.Join(' ', WordTokens.Of(entry)), entry));
    }

    // AC8 — a stored row is judged again
    public sealed class ScenarioAStoredRow
    {
        [Fact]
        public void TheListSurvivesTheRoundTrip()
        {
            var original = TalkSnapshots.DjLine("A timeless song.") with { ListedWords = ShippedTalkWords.Entries };

            var back = TalkSnapshotJson.Deserialize(TalkSnapshotJson.Serialize(original));

            Assert.Equal(ShippedTalkWords.Entries, back.ListedWords);
        }

        [Fact]
        public void ARowStoredWithoutTheListStillReads()
        {
            var json = JsonNode.Parse(TalkSnapshotJson.Serialize(TalkSnapshots.DjLine("A timeless song.")))?.AsObject();
            Assert.NotNull(json);
            json.Remove("listedWords"); // a row stored before the field existed

            var back = TalkSnapshotJson.Deserialize(json.ToJsonString());

            Assert.Null(back.ListedWords);
        }

        [Fact]
        public void JudgingItAgainGivesTheSameVerdict()
        {
            var again = Judge(TalkSnapshotJson.Deserialize(TalkSnapshotJson.Serialize(Dj("What a timeless song."))));

            Assert.Equal(new RuleFlag(
                "The line holds a word or phrase the station has marked as overused.",
                "Write it without \"timeless\".",
                "timeless"), again);
        }
    }

    // Sad path
    // AC9 — "unleashed" with only "unleash" listed
    public sealed class ScenarioAnotherFormOfTheWord
    {
        [Fact]
        public void NoFlag() => Assert.Null(Judge(Dj("It unleashed a storm.", new TalkList<string>(["unleash"]))));
    }

    // Sad path
    // AC10 — "journey" is listed and the word is part of a name
    public sealed class ScenarioAName
    {
        [Fact]
        public void TheTracksArtistDoesNotCount() => Assert.Null(Judge(WithTrack(new TalkTrack("Dancing Queen", "Journey", "Hits", 1980, null))));

        [Fact]
        public void TheTracksTitleDoesNotCount() => Assert.Null(Judge(WithTrack(new TalkTrack("The Journey Home", "ABBA", "Hits", 1980, null))));

        [Fact]
        public void TheTracksAlbumDoesNotCount() => Assert.Null(Judge(WithTrack(new TalkTrack("Dancing Queen", "ABBA", "Journey", 1980, null))));

        [Fact]
        public void TheCrossingTracksTitleDoesNotCount() => Assert.Null(Judge(WithTrack(new TalkTrack("Dancing Queen", "ABBA", "Hits", 1980, new TalkTrack("The Journey Home", "ABBA", null, 1980, null)))));

        [Fact]
        public void TheCrossingTracksArtistDoesNotCount() => Assert.Null(Judge(WithTrack(new TalkTrack("Dancing Queen", "ABBA", "Hits", 1980, new TalkTrack("Song", "Journey", null, 1980, null)))));

        [Fact]
        public void TheCrossingTracksAlbumDoesNotCount() => Assert.Null(Judge(WithTrack(new TalkTrack("Dancing Queen", "ABBA", "Hits", 1980, new TalkTrack("Song", "ABBA", "Journey", 1980, null)))));

        [Fact]
        public void ADjsNameDoesNotCount() => Assert.Null(Judge(Dj("What a journey.") with { Speakers = new TalkList<TalkSpeaker>([new TalkSpeaker(1, "Captain Journey", TalkList<string>.Empty)]) }));

        [Fact]
        public void TheStationsNameDoesNotCount() => Assert.Null(Judge(Dj("What a journey.") with { Station = new TalkStation("Journey Radio", "friendly") }));
    }

    // Sad path
    // AC10 — "what a journey" over an ABBA track
    public sealed class ScenarioTheSameWordOutsideAName
    {
        [Fact]
        public void TheLineIsFlagged() => Assert.NotNull(Judge(WithTrack(new TalkTrack("Dancing Queen", "ABBA", "Hits", 1980, null))));
    }

    // Sad path
    // AC11 — a DJ whose card phrases hold "legendary"
    public sealed class ScenarioTheDjsOwnCatchphrase
    {
        [Fact]
        public void ThatDjIsNotFlagged() => Assert.Null(Judge(ChatWithCatchphrase("Morning, Sal.", "Morning, Flip.") with { Lines = new TalkList<TalkLine>([new TalkLine("HOST", "A legendary start.")]) }));

        [Fact]
        public void TheOtherDjInTheChatIsFlagged() => Assert.NotNull(Judge(ChatWithCatchphrase("Morning, Sal.", "A legendary start.")));
    }

    // Sad path
    // AC12 — a second try or a preview
    public sealed class ScenarioNotAFirstTryOnAir
    {
        [Fact]
        public void ASecondTryIsNotFlagged() => Assert.Null(Judge(Dj("What a timeless song.") with { Attempt = 2 }));

        [Fact]
        public void ASecondTryChatIsNotFlagged() => Assert.Null(Judge(Chat("Morning, Sal.", "A legendary start.") with { Attempt = 2 }));

        [Fact]
        public void APreviewIsNotFlagged() => Assert.Null(Judge(Dj("What a timeless song.") with { Preview = true }));
    }

    // Sad path
    // AC13 — there is no list
    public sealed class ScenarioNoList
    {
        [Fact]
        public void AnEmptyListFlagsNothing() => Assert.Null(Judge(Dj("What a timeless song.", TalkList<string>.Empty)));

        [Fact]
        public void ARowWithNoListFlagsNothing() => Assert.Null(Judge(Dj("What a timeless song.") with { ListedWords = null }));
    }

    // Happy path
    // The description says what the owner can expect on air
    public sealed class ScenarioTheDescription
    {
        [Fact]
        public void SaysAListedWordCanStillAirOnTheSecondTry() =>
            Assert.Contains(
                "A line with a listed word is written again once, and the DJ is told which words to avoid. If the second try still uses one, it airs anyway.",
                new OverusedWordsRule().Describe().WhatItDoes);
    }

    // Decided behaviour with no pending fact
    public sealed class ScenarioChatEdges
    {
        [Fact]
        public void ASideWithoutAPersonaIdIsStillJudged() =>
            Assert.NotNull(Judge(Chat("Morning, Sal.", "A legendary start.") with
            {
                Chat = new TalkChatFields(60, 200, 15, 1, null, TalkList<int>.Empty),
            }));

        [Fact]
        public void APhraseDoesNotSpanTwoLines() => Assert.Null(Judge(Chat("You are in for", "a treat today.")));
    }
}
