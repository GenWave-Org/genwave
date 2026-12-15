namespace GenWave.MediaLibrary.YearLookup;

using System.Net.Http.Headers;

/// <summary>
/// Process-wide MusicBrainz pacing gate (SPEC F76.1): guarantees at least <see cref="MinInterval"/>
/// between the START of one request and the next, no matter how many callers race to acquire it.
///
/// Registered as a singleton (see <c>MediaLibraryServiceCollectionExtensions</c>), so every call
/// <see cref="MusicBrainzYearLookup"/> makes shares the same clock — a future second call site, or a
/// live bump to <c>Library:EnrichmentConcurrency</c>, can never race past the limit the way a
/// per-caller <c>Task.Delay</c> baked into one loop could. The gate lives here, in front of the HTTP
/// call itself, rather than in the caller that happens to drive it today.
///
/// <see cref="TimeProvider"/> is injected — never <see cref="TimeProvider.System"/> read directly —
/// so a spec can drive this gate with a fake clock and assert the pacing ceiling deterministically,
/// without an actual multi-second sleep (STORY-200).
/// </summary>
public sealed class MusicBrainzRateLimiter(TimeProvider timeProvider)
{
    /// <summary>
    /// Steady spacing between request STARTS. MusicBrainz's floor is an average of one request per
    /// second (SPEC F76.1); 1.1 s leaves headroom so network jitter cannot bunch two arrivals inside
    /// the same second and draw a 503.
    /// </summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1.1);

    /// <summary>Back-off after a 503 that carried no usable <c>Retry-After</c>.</summary>
    public static readonly TimeSpan DefaultHoldOff = TimeSpan.FromSeconds(2);

    /// <summary>Ceiling on any single back-off, so a hostile or buggy <c>Retry-After</c> cannot park the gate for long.</summary>
    public static readonly TimeSpan MaxHoldOff = TimeSpan.FromSeconds(60);

    // A semaphore, not a plain lock, because the critical section awaits (Task.Delay) while held —
    // `lock` cannot straddle an await. This serializes "read the last start time, wait out any
    // remaining gap, stamp a new start time" as one atomic unit, so two callers racing to acquire
    // the gate can never both observe the gap as already elapsed and both proceed together.
    readonly SemaphoreSlim gate = new(1, 1);
    readonly object holdLock = new();
    DateTimeOffset? lastRequestStartedAt;
    DateTimeOffset? holdUntil;

    /// <summary>
    /// Pushes the next permitted request start out to at least <paramref name="duration"/> from now
    /// (clamped to <see cref="MaxHoldOff"/>) — called when MusicBrainz answers 503. Holds only ever
    /// extend, never shorten, an existing hold.
    /// </summary>
    public void HoldOff(TimeSpan duration)
    {
        var clamped = duration < TimeSpan.Zero ? TimeSpan.Zero : duration > MaxHoldOff ? MaxHoldOff : duration;
        var until = timeProvider.GetUtcNow() + clamped;
        lock (holdLock)
        {
            if (holdUntil is not { } existing || until > existing)
                holdUntil = until;
        }
    }

    /// <summary>
    /// <see cref="HoldOff(TimeSpan)"/> driven by a response's <c>Retry-After</c> header (delta-seconds
    /// or HTTP-date); falls back to <see cref="DefaultHoldOff"/> when the header is absent.
    /// </summary>
    public void HoldOff(RetryConditionHeaderValue? retryAfter)
    {
        if (retryAfter?.Delta is { } delta)
            HoldOff(delta);
        else if (retryAfter?.Date is { } date)
            HoldOff(date - timeProvider.GetUtcNow());
        else
            HoldOff(DefaultHoldOff);
    }

    /// <summary>
    /// Waits, if necessary, until <see cref="MinInterval"/> has elapsed since the previous caller's
    /// request started, then reserves this instant as the new "last start" before returning — the
    /// caller is expected to begin its HTTP request immediately afterward.
    /// </summary>
    public async Task WaitTurnAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var now = timeProvider.GetUtcNow();
            var earliest = lastRequestStartedAt is { } last ? last + MinInterval : now;
            lock (holdLock)
            {
                if (holdUntil is { } hold && hold > earliest)
                    earliest = hold;
            }

            var remaining = earliest - now;
            if (remaining > TimeSpan.Zero)
                await Task.Delay(remaining, timeProvider, ct);

            lastRequestStartedAt = timeProvider.GetUtcNow();
        }
        finally
        {
            gate.Release();
        }
    }
}
