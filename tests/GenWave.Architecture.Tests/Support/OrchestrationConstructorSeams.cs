using System.Reflection;

namespace GenWave.Architecture.Tests.Support;

/// <summary>
/// SPEC F193.2 (STORY-460, PLAN T537) — every public constructor in
/// <see cref="ProductionAssemblies.Orchestration"/>, reflected: no parameter with a default value
/// whose type is an interface (an "optional seam"). A seam a caller may leave unwired is a required
/// nullable (<c>IFoo? foo</c>, no default), so every call site names what it passes. The rule is
/// absolute: no baseline, no exceptions. Deliberately NOT wired through the shared
/// L1-L11/<see cref="ExemptionBaseline"/> apparatus: this rule is not one of CONTRIBUTING.md's
/// numbered laws, and <c>Story290_DependencyLaws.cs</c> requires every
/// <see cref="ArchitectureExemption.LawId"/> be a member of <see cref="LawId.All"/>.
/// </summary>
internal static class OrchestrationConstructorSeams
{
    /// <summary>Every <c>"DeclaringType.FullName.ParameterName"</c> pair, across every public
    /// instance constructor <paramref name="assembly"/> declares, whose parameter both has a
    /// default value and is typed as an interface — SPEC F193.2's own Given/When/Then, read
    /// directly off the compiled assembly rather than any one type at a time.</summary>
    public static IReadOnlyList<string> FindOptionalInterfaceParameters(Assembly assembly) =>
        (from type in LoadableTypes(assembly)
         from ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
         from parameter in ctor.GetParameters()
         where parameter.HasDefaultValue && parameter.ParameterType.IsInterface
         select $"{type.FullName}.{parameter.Name}")
        .Distinct(StringComparer.Ordinal)
        .OrderBy(entry => entry, StringComparer.Ordinal)
        .ToList();

    /// <summary><see cref="Assembly.GetTypes"/> throws <see cref="ReflectionTypeLoadException"/>
    /// whole-assembly on a single type's partial load failure; that exception's own
    /// <see cref="ReflectionTypeLoadException.Types"/> still carries every type that DID load (with a
    /// null slot per failure), so the scan degrades to "every loadable type" instead of throwing away
    /// the whole result. Deliberately not <see cref="Assembly.GetExportedTypes"/> — that would silently
    /// narrow the scan to public types only, past internal classes with public constructors SPEC
    /// F193.2 must still catch.</summary>
    static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }
}
