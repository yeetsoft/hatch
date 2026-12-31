using System.Text.RegularExpressions;

namespace Hatch.Cli.Tests;

/// <summary>
/// Which CI runs wait, and which are cancelled, is two lines of
/// <c>.github/workflows/ci.yml</c> (HA-4179). A mistake in either shows only
/// after it merges, as a queue of full trunk runs or as a trunk bug for a run
/// nobody broke. So the two lines are pinned here, and a change to one has to
/// come past this test and the reasons it gives.
/// </summary>
public sealed class CiConcurrencyTests
{
    // The top-level block: its key at the margin, then the indented, blank and
    // comment lines under it. A job's own `concurrency:` is indented, and a
    // comment naming the key starts with `#`, so neither matches.
    private static readonly Regex Block = new(@"^concurrency:[ \t]*\r?\n(?<body>(?:(?:[ \t#].*)?\r?\n)*)", RegexOptions.Multiline);

    private const string Group =
        "group: ci-${{ github.event_name == 'pull_request' && github.ref || github.event_name == 'push' && format('push-{0}', github.ref) || github.run_id }}";

    private const string Cancel = "cancel-in-progress: ${{ github.event_name == 'pull_request' }}";

    [Fact]
    public void TrunkRunsShareOneGroup_AndARunInProgressIsNeverCancelled()
    {
        var workflow = File.ReadAllText(Path.Combine(Root(), ".github", "workflows", "ci.yml"));

        var lines = Block.Match(workflow).Groups["body"].Value
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'));

        Assert.True(
            lines.SequenceEqual([Group, Cancel]),
            $"""
            .github/workflows/ci.yml: the top-level `concurrency:` block is not the two lines this test pins:
              {Group}
              {Cancel}
            Trunk pushes share one group, so a burst of merges runs two of them and not all.
            A trunk run is never cancelled partway: that fails the `CI` gate, which files a trunk bug.
            If the change keeps both, change the lines here too.
            """);
    }

    /// <summary>The repository, found the way the other tests that open a file in it find it.</summary>
    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".github", "ci-scope.sh"))) return directory.FullName;
        }

        throw new FileNotFoundException($"Could not find .github/ci-scope.sh above {AppContext.BaseDirectory}.");
    }
}
