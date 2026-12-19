using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>
/// Sign-in spacing (F222.3). A sign-in is the DJ's whole name or one of their usual openers (<see cref="SignInSpacing.IsSignIn"/>). After one, the next
/// is due 5 to 10 of the DJ's lines later (<see cref="SignInSpacing.IsDue"/>). Shaping: when not due, one note asks the line to leave them out. Judging: a sign-in
/// line that is not due is flagged on the first attempt only (attempt 2 airs anyway), and a preview is never judged. Pure over the snapshot, no memo.
/// This rule owns sign-ins: <c>repeat-phrases</c> and <c>varied-openers</c> still exempt them, so nothing is flagged twice.
/// </summary>
public sealed class SignInSpacingRule : IShapingTalkRule, IJudgingTalkRule
{
    public string Id => SignInSpacing.RuleId;

    public TalkKinds CanCover => TalkKinds.DjLine;

    public TalkKinds OnByDefault => TalkKinds.DjLine;

    public TalkRuleDescription Describe() => new(
        "Says their name or usual greeting only now and then",
        $"After a DJ says their own name or starts a line with their usual opening words, the next time is left {SignInSpacing.MinGap} to {SignInSpacing.MaxGap} of their lines later, a different number each time. In between, the line is asked to leave them out, and a first try that says them anyway is flagged. A line that is re-asked is never flagged, and a preview is never judged.",
        "A name or a greeting said every line sounds like a tic, and a fixed pattern would sound robotic.",
        "Captain Flip said his name two lines ago, so this line is asked to leave it out.");

    public ValueTask<RuleShaping?> ShapeAsync(TalkSnapshot before, CancellationToken ct)
    {
        if (before.Kind != TalkKinds.DjLine || SignInSpacing.IsDue(before))
            return ValueTask.FromResult<RuleShaping?>(null);

        var openers = SignInSpacing.UsualOpeners(before);
        var note = openers.Count == 0
            ? "Don't say your name in this line."
            : $"Don't say your name or open with {Quoted(openers)} in this line.";
        return ValueTask.FromResult<RuleShaping?>(new RuleShaping(note, null));
    }

    public RuleFlag? Judge(TalkSnapshot after)
    {
        if (after.Kind != TalkKinds.DjLine || after.Preview || after.Attempt > 1 || after.Speakers.FirstOrDefault() is not { } speaker)
            return null;

        var openers = SignInSpacing.UsualOpeners(after);
        var signIn = after.Lines.FirstOrDefault(line => SignInSpacing.IsSignIn(line.Text, speaker.Name, openers));
        if (signIn is null || SignInSpacing.IsDue(after))
            return null;

        var ask = openers.Count == 0
            ? "Write the line again without your name."
            : $"Write the line again without your name and without starting {Quoted(openers)}.";
        return new RuleFlag(
            "The line says the DJ's name or their usual opening words too soon after the last time.",
            ask,
            signIn.Text);
    }

    private static string Quoted(IReadOnlyList<string> openers) =>
        string.Join(" or ", openers.Select(opener => $"\"{opener}\""));
}
