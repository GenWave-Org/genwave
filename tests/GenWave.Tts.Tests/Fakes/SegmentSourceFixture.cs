namespace GenWave.Tts.Tests.Fakes;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The one <see cref="TtsSegmentSource"/> render fixture (gh-#819): a temp cache root, a recording synthesizer,
/// a builder that defaults every ambient cache to "no rules", and a dispose that removes both temp directories.
/// A scenario overrides only what its Given changes.
/// </summary>
public abstract class SegmentSourceFixture : IAsyncLifetime
{
    protected readonly string CacheRoot = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    protected readonly FakeTtsSynthesizer Synth = new();

    protected TtsSegmentSource Source(
        string copyText = "Coming up next.",
        ActivePersonaCorrectionsCache? personaCorrections = null,
        ActivePersonaPronunciationRulesCache? personaPronunciations = null,
        ActivePersonaPaceCache? personaPace = null,
        ILogger<TtsSegmentSource>? logger = null) =>
        new(
            new FakeSegmentCopyWriter(copyText), Synth, new FakeLoudnessAnalyzer(), new FakeCueAnalyzer(),
            NoCorrections.Provider(), personaCorrections ?? NoCorrections.PersonaCache(), NoCorrections.PronunciationProvider(),
            personaPronunciations ?? NoCorrections.PersonaPronunciationCache(), personaPace ?? NoCorrections.PersonaPaceCache(),
            new TestOptionsMonitor<TtsOptions>(new TtsOptions { CacheRoot = CacheRoot, Format = "wav" }),
            logger ?? NullLogger<TtsSegmentSource>.Instance, TestActiveEngine.Named("kokoro"));

    public abstract Task InitializeAsync();

    public Task DisposeAsync()
    {
        if (Directory.Exists(CacheRoot)) Directory.Delete(CacheRoot, recursive: true);
        if (Directory.Exists(Synth.OutputDirectory)) Directory.Delete(Synth.OutputDirectory, recursive: true);
        return Task.CompletedTask;
    }
}
