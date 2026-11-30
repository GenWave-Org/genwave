using Microsoft.Extensions.Time.Testing;
using GenWave.Host.Announcements;

namespace GenWave.Host.Tests.Fakes;

/// <summary>gh-#835 — a <see cref="QueuedAnnouncements"/> already past its start-up hold and holding
/// nothing, for guardian specs that are about something else and expect a past-grace claim to re-arm.</summary>
static class QueuedAnnouncementsPastStartup
{
    public static QueuedAnnouncements Create()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var queued = new QueuedAnnouncements(clock);
        clock.Advance(QueuedAnnouncements.HoldFor);
        return queued;
    }
}
