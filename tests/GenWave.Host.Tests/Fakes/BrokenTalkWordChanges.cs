using GenWave.Core.TalkRules;

namespace GenWave.Host.Tests.Fakes;

/// <summary>A word-changes store with a bug in it (not a database failure): every call throws <see cref="InvalidOperationException"/>.</summary>
internal sealed class BrokenTalkWordChanges : ITalkWordChanges
{
    public ValueTask<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken ct) => throw new InvalidOperationException("A bug.");

    public ValueTask SetAsync(string entry, bool listed, CancellationToken ct) => throw new InvalidOperationException("A bug.");

    public ValueTask ClearAsync(string entry, CancellationToken ct) => throw new InvalidOperationException("A bug.");
}
