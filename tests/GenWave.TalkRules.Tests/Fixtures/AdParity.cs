using GenWave.Ads;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Tts;

namespace GenWave.TalkRules.Tests.Fixtures;

/// <summary>Runs one ad reply through a rule on a snapshot the real <see cref="AdSnapshotSource"/> built.</summary>
internal static class AdParity
{
    public const string SponsorName = "Cravin's Diner";
    public const string SponsorPhone = "222-0100";

    static readonly DateTimeOffset Now = new(2026, 11, 22, 12, 0, 0, TimeSpan.FromHours(-6));

    /// <summary>A 3 second spot by default, so a one-sentence case reads inside both the floor (1.5 s, gh-#1139) and the
    /// ceiling (4.2 s) and trips only the family it is about; 40 percent tolerance, an owner sponsor with a phone on file,
    /// audience Everyone.</summary>
    public static AdScriptValidationRequest Request(
        AudiencePosture posture = AudiencePosture.Everyone, bool packOwned = false, string? phone = SponsorPhone,
        int spotSeconds = 3) =>
        new(posture, 400, spotSeconds, 0.4, SponsorName, phone, packOwned);

    public static IPatterDurationEstimator Heuristic { get; } = new FixedDurationEstimator(TimeSpan.FromSeconds(5), PatterEstimateConfidence.Heuristic);

    public static TalkSnapshot Snapshot(string reply, AdScriptValidationRequest request, IPatterDurationEstimator estimator) =>
        new AdSnapshotSource(estimator)
            .BuildAsync(new AdSnapshotInput(reply, request, "GenWave", Now, "America/Edmonton", 1), CancellationToken.None)
            .AsTask().GetAwaiter().GetResult();

    /// <summary>Whether the rule flags each case.</summary>
    public static List<bool> Verdicts(IJudgingTalkRule rule, IReadOnlyList<AdParityCase> cases) =>
        [.. cases.Select(c => rule.Judge(Snapshot(c.Reply, c.Request, c.Estimator)) is not null)];

    static readonly IJudgingTalkRule[] AdRules = [new FitsTimeRule(), new OtherBrandsRule(), new CleanLanguageRule(), new PhoneNumberRule()];

    /// <summary>How many of the four ad rules flag the case. A case must trip at most one, so a second family cannot hide behind the first.</summary>
    public static int FamiliesTripped(AdParityCase c)
    {
        var snapshot = Snapshot(c.Reply, c.Request, c.Estimator);
        return AdRules.Count(rule => rule.Judge(snapshot) is not null);
    }

    /// <summary>Exactly <paramref name="length"/> characters of plain two-letter words, ending on a letter, for length control.</summary>
    public static string Words(int length) => string.Concat(Enumerable.Repeat("so ", length)).Substring(0, length);
}
