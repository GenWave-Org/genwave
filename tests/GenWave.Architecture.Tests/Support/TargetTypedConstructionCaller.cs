namespace GenWave.Architecture.Tests.Support;

/// <summary>Self-proof fixture for <see cref="ConstructorCallSiteScan"/> (gh-#828): builds
/// <see cref="TargetTypedConstructionSubject"/> only via target-typed <c>new()</c> — the exact form
/// the old text scan was blind to — once directly and once inside a lambda, whose body compiles into
/// a nested closure class the scan must roll up to this outermost type.</summary>
internal static class TargetTypedConstructionCaller
{
    public static TargetTypedConstructionSubject Direct()
    {
        return new();
    }

    public static Func<TargetTypedConstructionSubject> InLambda()
    {
        return () => new();
    }
}
