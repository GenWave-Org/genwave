using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace GenWave.Architecture.Tests.Support;

/// <summary>
/// Which types call a given type's constructor, read from compiled IL (gh-#828, SPEC F193.4) — the
/// semantic replacement for STORY-451's text scan, which matched the literal <c>new Orchestrator(</c>
/// and so could not see a target-typed <c>return new(…)</c>. Every <c>newobj</c>/<c>call</c> whose
/// operand is a <c>.ctor</c> of the named type is a hit, however the C# spelled it.
///
/// <b>Two token shapes.</b> From another assembly the constructor is a <c>MemberReference</c> whose
/// parent is a <c>TypeReference</c>; inside the declaring assembly itself it is a bare
/// <c>MethodDefinition</c>. Both are resolved, so the scan holds whichever assembly it is pointed at.
///
/// <b>Attribution.</b> Hits roll up to the OUTERMOST declaring type (<see cref="IlTokenWalker"/>), so
/// a call from a lambda's closure class or an async state machine is attributed to the hand-written
/// type that owns it. Method granularity is deliberately not reported: a lambda's compiler-generated
/// method name says nothing a reviewer can act on.
///
/// <b>The one known gap</b> is <see cref="IlTokenWalker"/>'s: <c>calli</c>, and pure reflection
/// (<c>Activator.CreateInstance</c>, <c>ConstructorInfo.Invoke</c>), which names no constructor token.
/// </summary>
internal static class ConstructorCallSiteScan
{
    /// <summary>The set of outermost declaring types (full names) in <paramref name="assemblyPaths"/>
    /// whose IL calls a constructor of <paramref name="declaringNamespace"/>.<paramref name="declaringName"/>.</summary>
    public static IReadOnlySet<string> CallingTypes(
        IEnumerable<string> assemblyPaths, string declaringNamespace, string declaringName)
    {
        var callers = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var assemblyPath in assemblyPaths)
        {
            foreach (var caller in CallingTypesIn(assemblyPath, declaringNamespace, declaringName))
                callers.Add(caller);
        }

        return callers;
    }

    static IEnumerable<string> CallingTypesIn(string assemblyPath, string declaringNamespace, string declaringName)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream);
        var reader = peReader.GetMetadataReader();

        var constructors = ResolveConstructors(reader, declaringNamespace, declaringName);
        if (constructors.Count == 0)
            return [];

        var callers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            if (CallsAny(reader, peReader, typeHandle, constructors))
                callers.Add(IlTokenWalker.OutermostDeclaringTypeFullName(reader, typeHandle));
        }

        return callers;
    }

    static Dictionary<EntityHandle, bool> ResolveConstructors(
        MetadataReader reader, string declaringNamespace, string declaringName)
    {
        var constructors = new Dictionary<EntityHandle, bool>();

        var typeReferences = reader.TypeReferences
            .Where(handle =>
            {
                var typeReference = reader.GetTypeReference(handle);
                return reader.GetString(typeReference.Namespace) == declaringNamespace
                    && reader.GetString(typeReference.Name) == declaringName;
            })
            .Select(handle => (EntityHandle)handle)
            .ToHashSet();
        if (typeReferences.Count > 0)
        {
            foreach (var handle in reader.MemberReferences)
            {
                var member = reader.GetMemberReference(handle);
                if (typeReferences.Contains(member.Parent) && reader.GetString(member.Name) == ".ctor")
                    constructors[handle] = true;
            }
        }

        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var typeDefinition = reader.GetTypeDefinition(typeHandle);
            if (reader.GetString(typeDefinition.Namespace) != declaringNamespace
                || reader.GetString(typeDefinition.Name) != declaringName)
                continue;

            foreach (var methodHandle in typeDefinition.GetMethods())
            {
                if (reader.GetString(reader.GetMethodDefinition(methodHandle).Name) == ".ctor")
                    constructors[methodHandle] = true;
            }
        }

        return constructors;
    }

    static bool CallsAny(
        MetadataReader reader, PEReader peReader, TypeDefinitionHandle typeHandle,
        IReadOnlyDictionary<EntityHandle, bool> constructors)
    {
        foreach (var methodHandle in reader.GetTypeDefinition(typeHandle).GetMethods())
        {
            var method = reader.GetMethodDefinition(methodHandle);
            if (method.RelativeVirtualAddress == 0)
                continue; // abstract, extern, or otherwise body-less — nothing to scan.

            var il = peReader.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            if (IlTokenWalker.ResolveTokens(il, constructors).Any())
                return true;
        }

        return false;
    }
}
