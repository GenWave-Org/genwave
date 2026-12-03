namespace GenWave.Host.Catalog;

/// <summary>
/// The shelf's New/Updated badge (gh-#539): <c>"new"</c> when an entry was added within the last
/// <see cref="WindowDays"/> days, else <c>"updated"</c> when it was updated within them, else
/// <see langword="null"/>. New wins when both apply. Decided on the host, not the browser, so a
/// server-rendered shelf and its hydrated copy always agree.
/// </summary>
public static class CatalogFreshness
{
    public const int WindowDays = 7;
    public const string New = "new";
    public const string Updated = "updated";

    public static string? Of(DateOnly? added, DateOnly? updated, DateOnly today) =>
        IsRecent(added, today) ? New
        : IsRecent(updated, today) ? Updated
        : null;

    // A date ahead of today (catalog clock ahead of this station's) still counts as recent.
    static bool IsRecent(DateOnly? date, DateOnly today) =>
        date is { } d && today.DayNumber - d.DayNumber < WindowDays;
}
