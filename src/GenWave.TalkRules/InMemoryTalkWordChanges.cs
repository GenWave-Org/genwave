using System.Collections.Concurrent;
using GenWave.Core.TalkRules;

namespace GenWave.TalkRules;

/// <summary>
/// The owner's list changes held in process memory. The stand-in
/// <see cref="TalkRuleServiceCollectionExtensions.AddTalkRules(Microsoft.Extensions.DependencyInjection.IServiceCollection)"/>
/// registers with TryAdd: the default for tests and for hosts without the Postgres store (the host replaces it with
/// <c>AddTalkWordChangesStore</c>); changes here do not survive a restart.
/// </summary>
public sealed class InMemoryTalkWordChanges : ITalkWordChanges
{
    private readonly ConcurrentDictionary<string, bool> stored = new(StringComparer.Ordinal);

    public ValueTask<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken ct) =>
        ValueTask.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool>(stored, StringComparer.Ordinal));

    public ValueTask SetAsync(string entry, bool listed, CancellationToken ct)
    {
        stored[entry] = listed;
        return ValueTask.CompletedTask;
    }

    public ValueTask ClearAsync(string entry, CancellationToken ct)
    {
        stored.TryRemove(entry, out _);
        return ValueTask.CompletedTask;
    }
}
