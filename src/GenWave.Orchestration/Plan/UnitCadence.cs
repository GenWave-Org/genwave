namespace GenWave.Orchestration;

/// <summary>
/// One "every N units" trigger (gh-#1061): due once N units have passed since it last fired, not
/// when the unit number is a multiple of N. Steady state is identical (N, 2N, 3N …), but a live
/// change lands at once: turning a cadence on after a long gap, or lowering N, fires on the next
/// planned unit instead of waiting for the next multiple. Unit 0 never fires and the first fire is
/// unit N (SPEC F42.1/F158.3's boot guard), because the count starts at 0.
/// </summary>
sealed class UnitCadence
{
    int lastFired;

    /// <summary>Whether the trigger is due at <paramref name="ordinal"/> under <paramref name="everyN"/>
    /// (0 or less = off). Pure: does not record a fire.</summary>
    public bool IsDue(int ordinal, int everyN) =>
        everyN > 0 && ordinal > 0 && ordinal - lastFired >= everyN;

    /// <summary>Fires when due and records it; a second call for the same unit never fires twice.</summary>
    public bool TryFire(int ordinal, int everyN)
    {
        if (!IsDue(ordinal, everyN)) return false;
        lastFired = ordinal;
        return true;
    }
}
