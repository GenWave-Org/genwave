using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>The list as shipped: <see cref="ShippedTalkWords.Entries"/>, with no owner changes.</summary>
public sealed class ShippedTalkWordList : ITalkWordList
{
    public Task<TalkList<string>> ReadAsync(CancellationToken ct) => Task.FromResult(ShippedTalkWords.Entries);
}
