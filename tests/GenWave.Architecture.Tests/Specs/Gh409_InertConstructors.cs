// gh-#409 — DI-registered constructors stay inert
//
// SEAMS.md generation (T216, F105.6) builds the real composition root and runs every registration's
// factory, so every adapter constructor really runs in CI. Today none of them does I/O; this rule
// keeps it that way. Scope: every adapter registered against a GenWave port, the exact set the
// generator constructs. What the scan can and can't see: ConstructorIoScan's remarks.

using System.Diagnostics;
using GenWave.Architecture.Tests.Support;
using GenWave.Host.Tests.Support;

namespace GenWave.Architecture.Tests.Specs;

public static class FeatureInertConstructors
{
    public sealed class ScenarioNoRegisteredAdapterDoesIoInItsConstructor
    {
        static readonly Type[] Adapters = SeamCompositionSnapshot
            .Capture(t => t.IsInterface && t.Namespace is { } ns
                && (ns == "GenWave" || ns.StartsWith("GenWave.", StringComparison.Ordinal)))
            .SelectMany(p => p.Adapters)
            .Select(a => a.AdapterType)
            .Distinct()
            .ToArray();

        readonly string[] violations = Adapters
            .SelectMany(t => ConstructorIoScan.ForbiddenCallsIn(t).Select(call => $"{t.FullName} → {call}"))
            .ToArray();

        [Fact]
        public void TheScanCoversTheRegisteredAdapters() => Assert.True(Adapters.Length > 50, $"only {Adapters.Length} adapters");

        [Fact]
        public void NoneDoesIo() => Assert.Empty(violations);
    }

    // Self-proof: the scan finds I/O in a constructor body and in a field initializer, and passes a
    // clean constructor. These fixtures are never constructed.
    public sealed class ScenarioTheScanCatchesTheMistake
    {
        [Fact]
        public void AFileReadInTheBodyIsFound() =>
            Assert.Contains("System.IO.File.ReadAllText", ConstructorIoScan.ForbiddenCallsIn(typeof(ReadsAFile)));

        [Fact]
        public void AProcessStartInAFieldInitializerIsFound() =>
            Assert.Contains("System.Diagnostics.Process.Start", ConstructorIoScan.ForbiddenCallsIn(typeof(StartsAProcess)));

        [Fact]
        public void AnHttpClientMadeButNotUsedIsClean() =>
            Assert.Empty(ConstructorIoScan.ForbiddenCallsIn(typeof(OnlyHoldsAClient)));
    }

    sealed class ReadsAFile
    {
        readonly string text;
        public ReadsAFile() => text = File.ReadAllText("/nope");
        public override string ToString() => text;
    }

    sealed class StartsAProcess
    {
        readonly Process? process = Process.Start("/bin/true");
        public override string ToString() => process?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    sealed class OnlyHoldsAClient
    {
        readonly HttpClient client = new();
        public override string ToString() => client.BaseAddress?.ToString() ?? "";
    }
}
