using System.Collections.Concurrent;

namespace GenWave.Host.Announcements;

/// <summary>gh-#835 — announcement ids the engine accepted a push for, so the re-arm sweep can
/// leave a row alone while its render is still waiting in the playout buffer. Without this, a
/// claim older than <see cref="AnnouncementLifecycleGuardianService.ReArmGrace"/> whose segment is
/// still queued is re-armed, re-claimed, rendered again and queued again: both copies air.
/// <para>In memory only. An api restart cannot know what it pushed before, while the engine still
/// holds that buffer, so every id counts as queued for <see cref="HoldFor"/> after start. An engine
/// restart that flushes the queue leaves the id here until <see cref="HoldFor"/> runs out, after
/// which the normal re-arm resumes.
/// Entries are never removed on air: a row whose aired write failed must not be re-armed while
/// its one airing is fresh either.</para></summary>
sealed class QueuedAnnouncements(TimeProvider timeProvider)
{
    /// <summary>Longest a pushed announcement can plausibly sit in the buffer (~10 min deep) before
    /// airing, with headroom.</summary>
    internal static readonly TimeSpan HoldFor = TimeSpan.FromMinutes(30);

    readonly ConcurrentDictionary<long, DateTimeOffset> pushedAt = new();
    readonly DateTimeOffset startedAt = timeProvider.GetUtcNow();

    public void MarkPushed(long announcementId) => pushedAt[announcementId] = timeProvider.GetUtcNow();

    public bool IsQueued(long announcementId)
    {
        var now = timeProvider.GetUtcNow();
        if (now - startedAt < HoldFor)
            return true;
        foreach (var (id, at) in pushedAt)
        {
            if (now - at >= HoldFor)
                pushedAt.TryRemove(new KeyValuePair<long, DateTimeOffset>(id, at));
        }
        return pushedAt.TryGetValue(announcementId, out var pushed) && now - pushed < HoldFor;
    }
}
