namespace GenWave.MediaLibrary.Station;

/// <summary>
/// One immutable snapshot, loaded on first read and dropped whole by <see cref="Clear"/>. A load that raced a
/// <see cref="Clear"/> is returned to its caller but never cached: the generation moves on every clear and a loader
/// only publishes if it has not. A failed load throws to the caller and caches nothing.
/// </summary>
sealed class SnapshotCache<T>(Func<CancellationToken, Task<T>> load) where T : class
{
    readonly object gate = new();
    T? cached;
    long generation;

    public async ValueTask<T> GetAsync(CancellationToken ct)
    {
        long seen;
        lock (gate)
        {
            if (cached is { } hit)
            {
                return hit;
            }

            seen = generation;
        }

        var loaded = await load(ct);
        lock (gate)
        {
            if (generation == seen)
            {
                cached = loaded;
            }
        }

        return loaded;
    }

    /// <summary>Call only after a write has committed.</summary>
    public void Clear()
    {
        lock (gate)
        {
            generation++;
            cached = null;
        }
    }
}
