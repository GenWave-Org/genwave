using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Host.Announcements;

namespace GenWave.Host.Engine;

/// <summary>gh-#835 — records every announcement the engine accepted into
/// <see cref="QueuedAnnouncements"/>, so the re-arm sweep skips it while it waits to air.</summary>
sealed class AnnouncementPushRecorder(ILiquidsoapControl inner, QueuedAnnouncements queued) : ILiquidsoapControl
{
    public Task<string?> OnAirNewestAsync(CancellationToken ct) => inner.OnAirNewestAsync(ct);

    public Task<EngineMetadata> MetadataAsync(string rid, CancellationToken ct) => inner.MetadataAsync(rid, ct);

    public async Task<EnginePushResult?> PushAsync(MediaItem item, double gainDb, CancellationToken ct)
    {
        var result = await inner.PushAsync(item, gainDb, ct);
        if (result is not null && AnnouncementMediaId.TryUnwrap(item.MediaId, out var announcementId))
            queued.MarkPushed(announcementId);
        return result;
    }
}
