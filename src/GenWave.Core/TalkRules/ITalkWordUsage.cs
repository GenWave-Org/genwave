namespace GenWave.Core.TalkRules;

/// <summary>
/// "How often did this air last week" (F221.16). Read-only: it writes nothing and calls no LLM. The entry need not be on the list.
/// An entry with no words comes back as a refusal, not an exception.
/// </summary>
public interface ITalkWordUsage
{
    Task<TalkWordUsage> UsageAsync(string entry, CancellationToken ct);
}
