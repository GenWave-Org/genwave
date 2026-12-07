// STORY-577 — Sign-ins are not repeats, and a re-asked DJ line is not flagged for them (SPEC F220.35, gh-#1146 · PLAN T816)
//
// BDD specification — xUnit.

using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests.Specs;

public static class FeatureRepeatPhrasesSignIns
{
    private const string Tic = "Ladies and gents we've just got started";
    private static readonly DateTimeOffset Then = new(2026, 11, 20, 12, 0, 0, TimeSpan.FromHours(-6));

    private static RuleFlag? Judge(string line, string[] said, int attempt = 1, bool chat = false, string station = "GenWave", string dj = "Sunrise Sal")
    {
        var recent = new TalkList<TalkRecentLine>([.. said.Select(text => new TalkRecentLine(1, text, Then))]);
        var snapshot = chat
            ? TalkSnapshots.Chat("Hello there.", "Hi.", line, "Indeed.") with
            {
                Chat = new TalkChatFields(60, 200, 15.0, 1, 2, TalkList<int>.Empty),
                Speakers = new TalkList<TalkSpeaker>(
                    [new TalkSpeaker(1, "Sunrise Sal", TalkList<string>.Empty), new TalkSpeaker(2, "Nova Q", TalkList<string>.Empty)]),
            }
            : TalkSnapshots.DjLine(line);
        if (!chat)
            snapshot = snapshot with { Speakers = new TalkList<TalkSpeaker>([new TalkSpeaker(1, dj, TalkList<string>.Empty)]) };
        return new RepeatPhrasesRule(new RepetitionCheck()).Judge(
            snapshot with { RecentLines = recent, Attempt = attempt, Station = new TalkStation(station, "friendly") });
    }

    // F220.35, gh-#1146 — a run holding the DJ's or the station's name is a sign-in
    public sealed class ScenarioSignIns
    {
        [Fact]
        public void TheDjsNameMakesNoRepeat() =>
            Assert.Null(Judge("Alright Sunrise Sal here, back with more.", ["Sure thing, sunrise sal here, back with more tunes."]));

        [Fact]
        public void TheStationsNameMakesNoRepeat() =>
            Assert.Null(Judge("Good morning GenWave, that was lovely.", ["Well good morning genwave, that was something."]));

        [Fact]
        public void AFirstNameAloneIsNotASignIn() =>
            Assert.NotNull(Judge("Sal here with you all morning long.", ["Yes sal here with you all morning long today."]));
    }

    // F220.35, gh-#1146 — a station name is free text: only its whole word sequence is a sign-in; a DJ name's filler words never exempt
    public sealed class ScenarioNamesAreNotWordBags
    {
        [Fact]
        public void AWordOfAMultiWordStationNameDoesNotExemptARun() =>
            Assert.NotNull(Judge("Good morning everybody let's get going.", ["Well good morning everybody let's get going today."], station: "The Morning Show"));

        [Fact]
        public void TheWholeMultiWordStationNameStillExemptsARun() =>
            Assert.Null(Judge("You're on the morning show with Sal.", ["Yes you're on the morning show with Sal again."], station: "The Morning Show"));

        [Fact]
        public void AFillerWordInTheDjsNameDoesNotExemptARun() =>
            Assert.NotNull(Judge("And that was a great one.", ["Well and that was a great one today."], dj: "Salt and Pepper"));
    }

    // F220.35, gh-#1146 — a DJ name is matched as a whole sequence, never by one word of it
    public sealed class ScenarioDjNamesAreWholeSequences
    {
        [Fact]
        public void AWordOfTheNameInAnotherPhraseDoesNotExempt() =>
            Assert.NotNull(Judge("Well let's flip it over to side two now.", ["Okay let's flip it over to side two now."], dj: "Captain Flip"));

        [Fact]
        public void AnotherWordOfTheNameDoesNotExempt() =>
            Assert.NotNull(Judge("Midnight whisper the stars are out tonight.", ["And midnight whisper the stars are out again."], dj: "Midnight Mabel"));

        [Fact]
        public void ABlankNameNeverExempts() =>
            Assert.NotNull(Judge(Tic + ".", [Tic + " today."], dj: "  "));
    }

    // F220.35, gh-#1146 — a real tic still flags
    public sealed class ScenarioRealTics
    {
        [Fact]
        public void ARepeatedTicFlags()
        {
            var flag = Judge(Tic + ".", [Tic + " today."]);
            Assert.NotNull(flag);
            Assert.Contains("ladies and gents", flag.Evidence, StringComparison.Ordinal);
        }

        [Fact]
        public void OnlyTheTicIsEvidenceWhenASignInSitsBesideIt()
        {
            var flag = Judge(
                "Mornin GenWave, Sunrise Sal here. That was Prince. " + Tic + ".",
                ["Mornin GenWave, Sunrise Sal here. That was Bowie. " + Tic + " again."]);
            Assert.NotNull(flag);
            Assert.Contains("ladies and gents", flag.Evidence, StringComparison.Ordinal);
            Assert.DoesNotContain("genwave", flag.Evidence, StringComparison.Ordinal);
            Assert.DoesNotContain("sunrise", flag.Evidence, StringComparison.Ordinal);
        }
    }

    // F220.35, gh-#1146 — only a DJ line's first attempt is flagged
    public sealed class ScenarioSecondTry
    {
        [Fact]
        public void TheFirstAttemptFlags() => Assert.NotNull(Judge(Tic + ".", [Tic + " today."], attempt: 1));

        [Fact]
        public void TheSecondAttemptIsNotFlagged() => Assert.Null(Judge(Tic + ".", [Tic + " today."], attempt: 2));
    }

    // F220.35, gh-#1146 — chats are unchanged
    public sealed class ScenarioChatsAreUnchanged
    {
        [Fact]
        public void ANameInARepeatedRunStillFlags() =>
            Assert.NotNull(Judge("Alright Sunrise Sal here, back with more.", ["Sure thing, sunrise sal here, back with more tunes."], chat: true));

        [Fact]
        public void ASecondAttemptStillFlags() => Assert.NotNull(Judge(Tic + ".", [Tic + " today."], attempt: 2, chat: true));
    }
}
