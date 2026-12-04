using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace GenWave.Architecture.Tests.Support;

/// <summary>
/// gh-#409: finds I/O calls in a type's constructor bodies (instance and static). SEAMS.md generation
/// runs every DI registration's factory for real, so a constructor that opens a socket, touches disk,
/// starts a process or opens a database connection would do that I/O inside CI.
///
/// <b>What it sees.</b> Direct calls, construction and delegate creation in the constructor IL that
/// name a forbidden BCL or Npgsql member (<see cref="Forbidden"/>), including field initializers, which
/// compile into the constructor.
///
/// <b>What it can't see.</b> Calls one step removed: a constructor calling its own helper method, a
/// lambda body, or another GenWave type that does the I/O. Reflection and <c>calli</c> too
/// (<see cref="IlTokenWalker"/>). The rule catches the plain mistake, not a deliberate bypass.
/// </summary>
internal static class ConstructorIoScan
{
    /// <summary>A forbidden (namespace, type) pair; <c>Members</c> null means every member, including
    /// the type's own constructor.</summary>
    internal sealed record ForbiddenType(string Namespace, string Name, IReadOnlySet<string>? Members = null);

    static readonly HashSet<string> HttpSends =
    [
        "Send", "SendAsync", "GetAsync", "GetStringAsync", "GetByteArrayAsync", "GetStreamAsync",
        "PostAsync", "PutAsync", "PatchAsync", "DeleteAsync",
    ];

    static readonly HashSet<string> DbOpens = ["Open", "OpenAsync", "OpenConnection", "OpenConnectionAsync"];

    internal static readonly IReadOnlyList<ForbiddenType> Forbidden =
    [
        new("System.Net.Sockets", "Socket"),
        new("System.Net.Sockets", "TcpClient"),
        new("System.Net.Sockets", "TcpListener"),
        new("System.Net.Sockets", "UdpClient"),
        new("System.Net.Sockets", "NetworkStream"),
        new("System.IO", "File"),
        new("System.IO", "Directory"),
        new("System.IO", "FileStream"),
        new("System.Diagnostics", "Process"),
        new("System.Net.Http", "HttpClient", HttpSends),
        new("System.Net.Http", "HttpMessageInvoker", HttpSends),
        new("System.Net.Http.Json", "HttpClientJsonExtensions"),
        new("Npgsql", "NpgsqlDataSource", DbOpens),
        new("Npgsql", "NpgsqlConnection", DbOpens),
    ];

    /// <summary>Every forbidden member <paramref name="type"/>'s constructors reference, as
    /// <c>Namespace.Type.Member</c>, distinct and sorted.</summary>
    public static IReadOnlyList<string> ForbiddenCallsIn(Type type)
    {
        using var stream = File.OpenRead(type.Assembly.Location);
        using var peReader = new PEReader(stream);
        var reader = peReader.GetMetadataReader();

        var forbidden = ResolveForbidden(reader);
        if (forbidden.Count == 0)
            return [];

        var typeDefinition = reader.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(type.MetadataToken));
        var hits = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var methodHandle in typeDefinition.GetMethods())
        {
            var method = reader.GetMethodDefinition(methodHandle);
            var name = reader.GetString(method.Name);
            if (name is not (".ctor" or ".cctor") || method.RelativeVirtualAddress == 0)
                continue;

            var il = peReader.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            foreach (var hit in IlTokenWalker.ResolveTokens(il, forbidden))
                hits.Add(hit);
        }

        return hits.ToList();
    }

    static Dictionary<EntityHandle, string> ResolveForbidden(MetadataReader reader)
    {
        var types = new Dictionary<EntityHandle, ForbiddenType>();
        foreach (var handle in reader.TypeReferences)
        {
            var typeReference = reader.GetTypeReference(handle);
            var ns = reader.GetString(typeReference.Namespace);
            var name = reader.GetString(typeReference.Name);
            var match = Forbidden.FirstOrDefault(f => f.Namespace == ns && f.Name == name);
            if (match is not null)
                types[handle] = match;
        }

        var members = new Dictionary<EntityHandle, string>();
        if (types.Count == 0)
            return members;

        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference || !types.TryGetValue(member.Parent, out var type))
                continue;

            var name = reader.GetString(member.Name);
            if (type.Members is null || type.Members.Contains(name))
                members[handle] = $"{type.Namespace}.{type.Name}.{name}";
        }

        return members;
    }
}
