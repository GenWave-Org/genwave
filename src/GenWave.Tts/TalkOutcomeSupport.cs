using GenWave.Core.Domain;
using GenWave.Core.TalkRules;

namespace GenWave.Tts;

/// <summary>
/// How a talk attempt's outcome is named by the rules flows: what an attempt with no usable text came to, and how a
/// <see cref="TalkLegacyOutcome"/> (the vocabulary the <c>legacy_outcome</c> column and the replay comparison keep) reads as a
/// rule-book <see cref="TalkOutcome"/>.
/// </summary>
internal static class TalkOutcomeSupport
{
    /// <summary>
    /// What a DJ-line attempt with no usable text came to, whichever flow decided it. A preview never templates:
    /// <c>WritePreviewAsync</c> turns the null reply into a failed preview and nothing airs, so Dropped whatever the kind. Else kinds
    /// that never air template copy are dropped (<see cref="TemplateCopyPolicy"/>, the same rule <c>TtsSegmentSource</c> drops by),
    /// the rest fall to the template rung. Announcement is the exception: a null return airs the owner's plain copy
    /// (<c>BreakRenderer</c>), so something does air from fallback, i.e. Template.
    /// </summary>
    internal static TalkLegacyOutcome NoTextOutcome(SegmentRequest request, bool preview) =>
        preview || (request.Kind != SegmentKind.Announcement && TemplateCopyPolicy.NeverAirsTemplateCopy(request.Kind))
            ? TalkLegacyOutcome.Dropped
            : TalkLegacyOutcome.Template;

    /// <summary>What the attempt came to, as a rule-book outcome.</summary>
    internal static TalkOutcome OutcomeOf(TalkLegacyOutcome legacy) => legacy switch
    {
        TalkLegacyOutcome.Passed or TalkLegacyOutcome.Trimmed => TalkOutcome.Accepted,
        TalkLegacyOutcome.ReAsked => TalkOutcome.ReAsked,
        TalkLegacyOutcome.Template => TalkOutcome.Template,
        TalkLegacyOutcome.Dropped => TalkOutcome.Dropped,
        _ => throw new ArgumentOutOfRangeException(nameof(legacy), legacy, "Unknown legacy outcome."),
    };
}
