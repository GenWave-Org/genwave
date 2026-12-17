namespace GenWave.Core.TalkRules;

/// <summary>Runs the switched-on rules for a kind of talk: shapers, then judges, over the same snapshot.</summary>
public interface ITalkRuleBook
{
    /// <summary>Every rule the book knows, sorted by id; how a rule's id becomes its plain name.</summary>
    IReadOnlyList<ITalkRule> Rules { get; }

    /// <summary>
    /// Each rule that can cover the kind, by id, with whether it is switched on: the stored switch, else the rule's own default (F220.22).
    /// The same answer a judge pass uses when the store can be read. Unlike a judge pass, a store that cannot be read throws here:
    /// the admin page must not show defaults as if they were saved (gh-#1049).
    /// </summary>
    ValueTask<IReadOnlyDictionary<string, bool>> SwitchesAsync(TalkKinds kind, CancellationToken ct);

    ValueTask<TalkShaping> ShapeAsync(TalkSnapshot before, CancellationToken ct);

    /// <summary>Every rule's verdict, switched-off ones included and marked off; reads the live switches each pass.</summary>
    ValueTask<TalkList<RuleVerdict>> JudgeAsync(TalkSnapshot after, CancellationToken ct);

    /// <summary>Tells every switched-on recording rule about accepted talk; returns the ids of recorders that threw.</summary>
    ValueTask<TalkList<string>> AcceptedAsync(TalkSnapshot accepted, CancellationToken ct);

    /// <summary>
    /// The second-try notes of the switched-on rules that cover the kind, sorted by rule id (F221.8).
    /// Blank notes are left out, and so is a rule whose note throws.
    /// </summary>
    ValueTask<TalkList<string>> ReaskNotesAsync(TalkSnapshot first, CancellationToken ct);
}
