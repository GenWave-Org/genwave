namespace GenWave.Architecture.Tests.Support;

/// <summary>
/// The outermost declaring types, across every built <c>src/</c> and <c>tests/</c> assembly, whose IL
/// calls <c>GenWave.Orchestration.Orchestrator</c>'s constructor (SPEC F193.4, gh-#828) — lifted from
/// STORY-451's text scan so Story451_ConstructionPins.cs and Story460_TheOrchestratorAfter.cs read ONE
/// scan. A static-readonly property: the IL walk over every assembly runs once and both specs share it.
/// </summary>
internal static class OrchestratorConstructionSites
{
    public static IReadOnlySet<string> Callers { get; } = ConstructorCallSiteScan.CallingTypes(
        BuiltAssemblies.Paths, "GenWave.Orchestration", "Orchestrator");

    public const string Builder = "GenWave.TestSupport.OrchestratorBuilder";

    public const string Root = "GenWave.Orchestration.OrchestrationServiceCollectionExtensions";
}
