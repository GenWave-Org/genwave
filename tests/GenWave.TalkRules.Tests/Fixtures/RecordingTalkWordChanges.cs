using GenWave.Core.TalkRules;

namespace GenWave.TalkRules.Tests.Fixtures;

/// <summary>A change store held in a dictionary that records every write, fails every call once <see cref="Failure"/> is set, and can hold reads open.</summary>
public sealed class RecordingTalkWordChanges : ITalkWordChanges
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, bool> stored = new(StringComparer.Ordinal);

    public List<string> Writes { get; } = [];

    public Exception? Failure { get; set; }

    public RecordingTalkWordChanges With(string entry, bool listed)
    {
        lock (gate)
        {
            stored[entry] = listed;
        }

        return this;
    }

    /// <summary>While set and not completed, every read takes its copy and then waits, so two open reads both see the list as it was before either write.</summary>
    public TaskCompletionSource? HoldReads { get; set; }

    public async ValueTask<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken ct)
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        Dictionary<string, bool> copy;
        lock (gate)
        {
            copy = new Dictionary<string, bool>(stored, StringComparer.Ordinal);
        }

        if (HoldReads is { } hold)
        {
            await hold.Task;
        }

        return copy;
    }

    public ValueTask SetAsync(string entry, bool listed, CancellationToken ct)
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        lock (gate)
        {
            Writes.Add($"set {entry} {listed.ToString().ToLowerInvariant()}");
            stored[entry] = listed;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ClearAsync(string entry, CancellationToken ct)
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        lock (gate)
        {
            Writes.Add($"clear {entry}");
            stored.Remove(entry);
        }

        return ValueTask.CompletedTask;
    }
}
