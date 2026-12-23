using System.Text.RegularExpressions;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Finds test classes that must carry <c>[Trait("Category", "Script")]</c> and don't (SPEC F223.6,
/// STORY-587). Works per file: when a file starts a repo script, every test class in it carries the
/// trait, because the call often sits in a helper the classes share. Mutation testing leaves these
/// tests out; tier 1 still runs them.
/// </summary>
internal static partial class ScriptTraitConventionGuard
{
    [GeneratedRegex(@"\bScriptProcess\.(Run|Start)|\b(GateHarness|EntrypointHarness|HomeSetupHarness|MutationHarness|MigrateShDatabase)\b|new ProcessStartInfo\(""bash""")]
    private static partial Regex StartsAScript();

    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex CommentLine();

    [GeneratedRegex(@"(?<attributes>(?:^[ \t]*\[.*\][ \t]*\r?\n)*)^[ \t]*public (?:sealed |partial )*class (?<name>\w+)", RegexOptions.Multiline)]
    private static partial Regex TestClass();

    /// <summary>Names of the classes in <paramref name="source"/> that need the trait and lack it.</summary>
    public static IReadOnlyList<string> FindViolations(string source)
    {
        var code = CommentLine().Replace(source, "");
        if (!StartsAScript().IsMatch(code))
            return [];

        return TestClass().Matches(code)
            .Where(match => !match.Groups["attributes"].Value.Contains("[Trait(\"Category\", \"Script\")]", StringComparison.Ordinal))
            .Select(match => match.Groups["name"].Value)
            .ToList();
    }
}
