using System.Text.RegularExpressions;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// Reads <c>mutation.yml</c> and the composite action its jobs end with, for the facts of STORY-591 and
/// STORY-592. Both come without their comments and blank lines, so a fact can't match a line that is
/// switched off.
/// </summary>
internal static class MutationWorkflow
{
    public static string Text => Live(".github", "workflows", "mutation.yml");

    public static string PublishAction => Live(".github", "actions", "publish-mutation-report", "action.yml");

    static string Live(params string[] path)
    {
        var text = File.ReadAllText(Path.Combine([MutationHarness.Repo, .. path]));
        return Regex.Replace(Regex.Replace(text, @"(?m)^[ \t]*(#.*)?\n", ""), @"(?m)[ \t]+#.*$", "");
    }

    public static string Job(string name)
    {
        var match = Regex.Match(Text, $@"^  {Regex.Escape(name)}:\n(.*?)(?=^  [a-z-]+:\n|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value : throw new InvalidOperationException($"mutation.yml has no job named {name}");
    }

    /// <summary>The script of a step's <c>run: |</c> block, in a job or in the composite action.</summary>
    public static string Script(string yaml, string step)
    {
        var match = Regex.Match(yaml,
            $@"(?m)^(?<indent> *)- name: {Regex.Escape(step)}\n(?:\k<indent>  .*\n)*?\k<indent>  run: \|\n(?<script>(?:\k<indent>    .*(?:\n|\z))+)");
        return match.Success ? match.Groups["script"].Value : throw new InvalidOperationException($"there is no script named {step}");
    }

    /// <summary>Every <c>run:</c> of the workflow and the action, with the lines indented below it.</summary>
    public static IReadOnlyList<string> RunBlocks() =>
        Regex.Matches(Text + PublishAction, @"(?m)^(?<indent>[ ]*)(?<dash>- )?run:.*\n(?:\k<indent>(?(dash)  ) .*\n)*")
            .Select(match => match.Value).ToList();

    /// <summary>Runs a step's script in <paramref name="temp"/>, which is also its <c>RUNNER_TEMP</c>, as
    /// GitHub runs a <c>run:</c> block that names no <c>shell:</c>: under <c>bash -e</c>.</summary>
    public static (int ExitCode, string StdOut, string StdErr) RunScript(
        string script, string temp, params (string Name, string Value)[] environment)
    {
        var file = Path.Combine(temp, "step.sh");
        File.WriteAllText(file, $"set -e\ncd '{temp}'\n{script}");

        var variables = environment.ToDictionary(pair => pair.Name, pair => pair.Value);
        variables["RUNNER_TEMP"] = temp;
        return ScriptProcess.RunWithEmptyEnvironment(file, ScriptProcess.MakeBinDir(), variables);
    }
}
