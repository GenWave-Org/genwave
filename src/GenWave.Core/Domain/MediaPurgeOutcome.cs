namespace GenWave.Core.Domain;

/// <summary>
/// Outcome of <see cref="Abstractions.IMediaPurge.PurgeUnavailableAsync"/> (gh-#113): the counts a
/// single SQL statement read atomically alongside the (possibly withheld) delete.
/// </summary>
/// <param name="Candidates">Rows unavailable longer than the requested window — what a purge would (or did) delete.</param>
/// <param name="LibraryTotal">Every row in <c>library.media</c> at decision time — the tripwire's denominator.</param>
/// <param name="Deleted">Rows actually deleted: 0 on a dry run or a tripped tripwire, else <paramref name="Candidates"/>.</param>
/// <param name="ConfirmedByCount">
/// True when this was a real (non-dry) purge whose operator-typed <c>confirmCount</c> (gh-#656)
/// equalled <paramref name="Candidates"/> at execution time — the only condition under which the
/// tripwire may be overridden. False on a dry run, with no confirmation, or when the count differed.
/// </param>
public sealed record MediaPurgeOutcome(int Candidates, int LibraryTotal, int Deleted, bool ConfirmedByCount = false)
{
    /// <summary>
    /// True when the candidates exceed half the library (gh-#113's mount-outage guard) and no
    /// matching confirmation overrode it (gh-#656) — the purge refused to delete anything. Exactly
    /// half is allowed; strictly more than half trips.
    /// </summary>
    public bool TripwireTripped => OverHalf && !ConfirmedByCount;

    /// <summary>True when the purge went over half the library because the operator confirmed the exact count (gh-#656).</summary>
    public bool TripwireOverridden => OverHalf && ConfirmedByCount;

    bool OverHalf => Candidates * 2 > LibraryTotal;
}
