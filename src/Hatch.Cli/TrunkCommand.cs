using System.Globalization;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// Each trunk build of a project: where, at which sha, what it came to, and for a
/// failing one the checks, since when and the issue fixing it - the terminal's own
/// reading of <c>GET /api/trunk-builds</c>.
/// </summary>
/// <remarks>
/// Read-only, and it sets nothing: naming the issue that fixes a trunk is a
/// person's or the board's. A session already running asks it before it fixes a
/// failure its own change did not cause.
/// </remarks>
public sealed class TrunkCommand(Cli cli)
{
    public static readonly string[] TrunkUsage =
    [
        "usage: hatch trunk [--project KEY] [--json]",
        "",
        "  One line per trunk build of the project: the trunk, the repository, the",
        "  first seven characters of the sha, and what the build came to. A failing",
        "  build adds the checks that failed, since when, and the issue fixing it - or",
        "  `nobody is fixing it`. A build still running with nothing failed yet reads",
        "  `still running`: ask again in a few minutes. With no trunk failing the last",
        "  line is `no trunk is failing`, and the exit is zero.",
        "",
        "  --project KEY    the project. Without it, the only project the key can see is used;",
        "                   where there are several, say which.",
        "  --json           the same builds as data, as the board serves them, and nothing else",
        "",
        "  It sets nothing. A failure that names an issue is that issue's to fix: leave it.",
    ];

    public const string NoneFailing = "no trunk is failing";

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, TrunkUsage);

        var json = false;
        string? projectKey = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--json") { json = true; continue; }
            if (arg == "--project")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    return Usage.Refuse(cli.Say, "--project takes a key", TrunkUsage);
                projectKey = args[++i].Trim();
                continue;
            }

            return Usage.Refuse(cli.Say, $"trunk does not take \"{arg}\"", TrunkUsage);
        }

        var project = await ProjectChoice.ResolveAsync(cli, projectKey, ct);
        if (project is null) return 1;

        // By repository, never by the build's own project key: a repository two
        // projects share is bound to only one of them.
        var canonicals = project.Repositories.Select(r => r.Canonical).ToHashSet(StringComparer.Ordinal);
        var builds = (await cli.Board.TrunkBuildsAsync(ct))
            .Where(b => canonicals.Contains(b.Canonical))
            .OrderBy(b => b.Canonical, StringComparer.Ordinal).ThenBy(b => b.Trunk, StringComparer.Ordinal)
            .ToList();

        if (json)
        {
            cli.Say.Line(JsonSerializer.Serialize(builds, HatchJson.Default.ListTrunkBuildDto));
            return 0;
        }

        foreach (var build in builds) cli.Say.Line(Line(build));
        if (!builds.Any(Failing)) cli.Say.Line(NoneFailing);
        return 0;
    }

    /// <summary>The rule the board's own attention panel uses: failed, or pending with a check already failed.</summary>
    private static bool Failing(TrunkBuildDto build) =>
        build.Verdict == BuildVerdicts.Failed || (build.Verdict == BuildVerdicts.Pending && build.Failing.Count > 0);

    private static string Line(TrunkBuildDto build)
    {
        var sha = build.Sha.Length > 7 ? build.Sha[..7] : build.Sha;
        var line = $"{build.Trunk} on {build.Canonical}  {sha}  {build.Verdict}";

        if (!Failing(build))
            return build.Verdict == BuildVerdicts.Pending ? line + "  still running" : line;

        IEnumerable<string> named = build.OutageChecks is { Count: > 0 } outage
            ? outage
            : build.Failing.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal);
        var checks = named.Distinct(StringComparer.Ordinal);
        line += "  " + string.Join(", ", checks);
        if (build.FailingSince is { } since)
            line += $"  since {since.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC";
        return line + (build.FixIssueKey is { Length: > 0 } key ? $"  fixed by {key}" : "  nobody is fixing it");
    }
}
