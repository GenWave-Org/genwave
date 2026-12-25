using System.Text.RegularExpressions;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Finds test classes that must carry <c>[Trait("Category", "Script")]</c> and don't (SPEC F223.6,
/// STORY-587). Works per file: when a file starts a repo script, every test class in it carries the
/// trait, because the call often sits in a helper the classes share. The trait is there so
/// mutation testing can leave these tests out; it doesn't change their tier.
/// </summary>
/// <remarks>
/// A test class is one that declares a <c>[Fact]</c> or <c>[Theory]</c> itself, static or not. A fact
/// belongs to the nearest class declared above it at a smaller indent, so this relies on the repo's
/// formatting. Database migrations piped into a test Postgres (<c>RunFileInContainer</c>) are fixture
/// setup for C# tests and don't count as starting a script.
/// </remarks>
internal static partial class ScriptTraitConventionGuard
{
    const string ScriptTrait = "[Trait(\"Category\", \"Script\")]";

    // The last alternative is a spec that loads ScriptProcess by reflection, by its full type name.
    [GeneratedRegex(@"\bScriptProcess\.(Run|Start)|\b(GateHarness|EntrypointHarness|HomeSetupHarness|MutationHarness|MigrateShDatabase)\b|new ProcessStartInfo\(""bash""|""GenWave\.Host\.Tests\.Support\.ScriptProcess""")]
    private static partial Regex StartsAScript();

    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex CommentLine();

    // Blank lines are allowed between the attributes and the class: that is where comments were.
    [GeneratedRegex(@"(?<attributes>(?:^[ \t]*(?:\[.*\][ \t]*)?\r?\n)*)^(?<indent>[ \t]*)public (?:(?:static|sealed|abstract|partial) )*class (?<name>\w+)", RegexOptions.Multiline)]
    private static partial Regex ClassDeclaration();

    [GeneratedRegex(@"^(?<indent>[ \t]*)\[(?:[^\]\r\n]*, *)?(?:Fact|Theory)\b", RegexOptions.Multiline)]
    private static partial Regex TestAttribute();

    /// <summary>Names of the classes in <paramref name="source"/> that need the trait and lack it.</summary>
    public static IReadOnlyList<string> FindViolations(string source)
    {
        var code = CommentLine().Replace(source, "");
        if (!StartsAScript().IsMatch(code))
            return [];

        var classes = ClassDeclaration().Matches(code);

        return TestAttribute().Matches(code)
            .Select(test => classes.LastOrDefault(declared => Encloses(declared, test)))
            .OfType<Match>()
            .Distinct()
            .Where(declared => !declared.Groups["attributes"].Value.Contains(ScriptTrait, StringComparison.Ordinal))
            .Select(declared => declared.Groups["name"].Value)
            .ToList();
    }

    static bool Encloses(Match declared, Match test) =>
        declared.Index < test.Index && declared.Groups["indent"].Length < test.Groups["indent"].Length;
}
