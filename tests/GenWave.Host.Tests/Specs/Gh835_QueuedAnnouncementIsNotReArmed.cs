// gh-#835 — a claimed announcement whose segment is still waiting in the playout buffer must not be
// re-armed: the re-arm would render and queue it again, and both copies would air. Pushes the engine
// accepts are recorded; the re-arm sweep skips those ids until QueuedAnnouncements.HoldFor runs out.
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Host.Announcements;
using GenWave.Host.Engine;
using GenWave.Host.Tests.Fakes;

namespace GenWave.Host.Tests.Specs;

public static class Gh835FeatureAQueuedAnnouncementIsNotReArmed
{
    const long AnnouncementId = 42;

    static MediaItem AnnouncementItem() =>
        new(AnnouncementMediaId.Wrap(AnnouncementId, "tts:abc"), "/tts/abc.wav", "Announcement", new GenWave.Core.Domain.Loudness(-14, -1, true));

    sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new(DateTimeOffset.Parse("2026-11-30T12:00:00Z"));
        public FakeAnnouncementLifecycle Lifecycle { get; } = new() { ClaimedPastGraceResult = [AnnouncementId] };
        public QueuedAnnouncements Queued { get; }
        public AnnouncementLifecycleGuardianService Guardian { get; }

        public Rig(bool pastStartup = true)
        {
            Lifecycle.ReArmSucceedsFor.Add(AnnouncementId);
            Queued = new QueuedAnnouncements(Time);
            if (pastStartup) Time.Advance(QueuedAnnouncements.HoldFor);
            Guardian = new AnnouncementLifecycleGuardianService(
                Lifecycle, Queued, Time, NullLogger<AnnouncementLifecycleGuardianService>.Instance);
        }

        public Task PushThrough(ILiquidsoapControl engine, MediaItem item) =>
            new AnnouncementPushRecorder(engine, Queued).PushAsync(item, 0, CancellationToken.None);

        public Task Sweep() => Guardian.SweepOnceAsync(CancellationToken.None);
    }

    sealed class DecliningEngine : ILiquidsoapControl
    {
        public Task<string?> OnAirNewestAsync(CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<EngineMetadata> MetadataAsync(string rid, CancellationToken ct) =>
            Task.FromResult(new EngineMetadata(new Dictionary<string, string>()));
        public Task<EnginePushResult?> PushAsync(MediaItem item, double gainDb, CancellationToken ct) =>
            Task.FromResult<EnginePushResult?>(null);
    }

    public sealed class ScenarioItsSegmentIsStillQueued
    {
        [Fact]
        public async Task ThePastGraceClaimIsNotReArmed()
        {
            // Given the engine accepted the announcement's segment ten minutes ago...
            var rig = new Rig();
            await rig.PushThrough(new FakeLiquidsoapControl(), AnnouncementItem());
            rig.Time.Advance(TimeSpan.FromMinutes(10));

            // When the sweep finds its claim past grace...
            await rig.Sweep();

            // Then it is left alone.
            Assert.Empty(rig.Lifecycle.ReArmCalls);
        }

        [Fact]
        public async Task OnceTheHoldRunsOutItIsReArmed()
        {
            // Given the segment never aired (e.g. the engine restarted and flushed its queue)...
            var rig = new Rig();
            await rig.PushThrough(new FakeLiquidsoapControl(), AnnouncementItem());
            rig.Time.Advance(QueuedAnnouncements.HoldFor);

            await rig.Sweep();

            // Then the normal re-arm resumes.
            Assert.Equal([AnnouncementId], rig.Lifecycle.ReArmCalls);
        }
    }

    public sealed class ScenarioTheApiJustRestarted
    {
        [Fact]
        public async Task NothingIsReArmedUntilTheHoldRunsOut()
        {
            // Given a fresh api, which cannot know what it pushed before the restart while the
            // engine still holds that buffer...
            var rig = new Rig(pastStartup: false);
            rig.Time.Advance(QueuedAnnouncements.HoldFor - TimeSpan.FromMinutes(1));

            await rig.Sweep();

            // Then a past-grace claim is held, not re-armed.
            Assert.Empty(rig.Lifecycle.ReArmCalls);
        }

        [Fact]
        public async Task AfterTheHoldItIsReArmed()
        {
            var rig = new Rig(pastStartup: false);
            rig.Time.Advance(QueuedAnnouncements.HoldFor);

            await rig.Sweep();

            Assert.Equal([AnnouncementId], rig.Lifecycle.ReArmCalls);
        }
    }

    public sealed class ScenarioThePushWasNotAccepted
    {
        [Fact]
        public async Task ADeclinedPushDoesNotHoldTheRow()
        {
            var rig = new Rig();
            await rig.PushThrough(new DecliningEngine(), AnnouncementItem());

            await rig.Sweep();

            Assert.Equal([AnnouncementId], rig.Lifecycle.ReArmCalls);
        }

        [Fact]
        public async Task AMusicPushDoesNotHoldTheRow()
        {
            var rig = new Rig();
            await rig.PushThrough(new FakeLiquidsoapControl(), new MediaItem("42", "/music/a.mp3", "Song", new GenWave.Core.Domain.Loudness(-14, -1, true)));

            await rig.Sweep();

            Assert.Equal([AnnouncementId], rig.Lifecycle.ReArmCalls);
        }
    }
}
