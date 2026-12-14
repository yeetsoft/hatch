using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// A project's known failures - checks that already fail on the trunk and are
/// not the fault of a change - listed, recorded and retired.
/// </summary>
/// <remarks>
/// Open to a key, like the routes under <c>ProjectKnownFailuresController</c>.
/// The project is the one named by <c>--project</c>, else the only one the key
/// can see; a ticket key is not taken, since the prompt names the project key.
/// </remarks>
public sealed class KnownFailureCommand(Cli cli)
{
    public static readonly string[] KnownFailureUsage =
    [
        "usage: hatch known-failure [--project KEY] [--all]",
        "       hatch known-failure add \"<name>\" --summary \"...\" --evidence \"...\" [--where \"...\"] [--project KEY]",
        "       hatch known-failure retire <id> [\"note\"] [--project KEY]",
        "",
        "  hatch known-failure                  the project's active known failures",
        "  hatch known-failure --all            ...and the retired ones, marked retired",
        "  hatch known-failure add \"name\" ...   record one, or re-confirm the active one of that name",
        "  hatch known-failure retire 7 \"why\"   retire one that no longer fails",
        "",
        "  --project KEY names the project. Without it, the only project the key can see is used;",
        "  where there are several, say which.",
        "  --summary says what it looks like and why no change caused it. --evidence says how it",
        "  was confirmed. --where names the platform or environment, where it is not everywhere.",
        $"  Limits: name {KnownFailureRequest.MaxName}, summary {KnownFailureRequest.MaxSummary}, where {KnownFailureRequest.MaxWhere}, "
            + $"evidence {KnownFailureRequest.MaxEvidence}, note {KnownFailureRetireRequest.MaxNote} characters.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, KnownFailureUsage);

        if (args is ["add", .. var addArgs]) return await AddAsync(addArgs, ct);
        if (args is ["retire", .. var retireArgs]) return await RetireAsync(retireArgs, ct);
        return await ListAsync(args, ct);
    }

    private async Task<int> ListAsync(string[] args, CancellationToken ct)
    {
        string? projectKey = null;
        var all = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--all") { all = true; continue; }
            if (arg == "--project")
            {
                if (!TryProject(args, ref i, out projectKey)) return Usage.Refuse(cli.Say, "--project takes a key", KnownFailureUsage);
                continue;
            }

            return Usage.Refuse(
                cli.Say,
                arg.StartsWith("--", StringComparison.Ordinal)
                    ? $"known-failure does not take \"{arg}\""
                    : $"known-failure does not take \"{arg}\" - say add or retire",
                KnownFailureUsage);
        }

        var project = await ResolveAsync(projectKey, ct);
        if (project is null) return 1;

        var failures = await cli.Board.KnownFailuresAsync(project.Id, all ? "all" : "false", ct);
        if (failures.Count == 0)
        {
            cli.Say.Line($"no known failures on {project.Key}");
            return 0;
        }

        var first = true;
        foreach (var failure in failures)
        {
            if (!first) cli.Say.Line("");
            first = false;

            var where = string.IsNullOrWhiteSpace(failure.Where) ? "" : $"  ({failure.Where})";
            var retired = failure.RetiredAt is null ? "" : "  [retired]";
            cli.Say.Line($"#{failure.Id}  {failure.Name}{where}{retired}");
            cli.Say.Line($"  {failure.Summary}");
            cli.Say.Line($"  confirmed by {failure.ConfirmedBy} on {Day(failure.ConfirmedAt)}");
            cli.Say.Line($"  {failure.Evidence}");
            if (failure.RetiredAt is { } at)
            {
                var note = string.IsNullOrWhiteSpace(failure.RetiredNote) ? "" : $": {failure.RetiredNote}";
                cli.Say.Line($"  retired by {failure.RetiredBy} on {Day(at)}{note}");
            }
        }

        return 0;
    }

    private async Task<int> AddAsync(string[] args, CancellationToken ct)
    {
        string? name = null, summary = null, evidence = null, where = null, projectKey = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--summary" or "--evidence" or "--where":
                    if (i + 1 >= args.Length) return Usage.Refuse(cli.Say, $"{arg} takes some words", KnownFailureUsage);
                    var value = args[++i];
                    if (arg == "--summary") summary = value;
                    else if (arg == "--evidence") evidence = value;
                    else where = value;
                    break;
                case "--project":
                    if (!TryProject(args, ref i, out projectKey)) return Usage.Refuse(cli.Say, "--project takes a key", KnownFailureUsage);
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                        return Usage.Refuse(cli.Say, $"known-failure add does not take \"{arg}\"", KnownFailureUsage);
                    if (name is not null)
                        return Usage.Refuse(cli.Say, "known-failure add takes its name as one argument - quote it", KnownFailureUsage);
                    name = arg;
                    break;
            }
        }

        name = name?.Trim();
        summary = summary?.Trim();
        evidence = evidence?.Trim();
        where = where?.Trim();

        if (string.IsNullOrEmpty(name)) return Usage.Refuse(cli.Say, "known-failure add needs a name", KnownFailureUsage);
        if (name.Contains('\n') || name.Contains('\r'))
            return Usage.Refuse(cli.Say, "the name is one line", KnownFailureUsage);
        if (string.IsNullOrEmpty(summary)) return Usage.Refuse(cli.Say, "known-failure add needs --summary", KnownFailureUsage);
        if (string.IsNullOrEmpty(evidence)) return Usage.Refuse(cli.Say, "known-failure add needs --evidence", KnownFailureUsage);

        if (TooLong("name", name, KnownFailureRequest.MaxName) is { } long1) return long1;
        if (TooLong("summary", summary, KnownFailureRequest.MaxSummary) is { } long2) return long2;
        if (where is { Length: > 0 } && TooLong("where", where, KnownFailureRequest.MaxWhere) is { } long3) return long3;
        if (TooLong("evidence", evidence, KnownFailureRequest.MaxEvidence) is { } long4) return long4;

        var project = await ResolveAsync(projectKey, ct);
        if (project is null) return 1;

        var recorded = await cli.Board.AddKnownFailureAsync(
            project.Id, new KnownFailureRequest(name, summary, string.IsNullOrEmpty(where) ? null : where, evidence), ct);
        if (recorded is null)
        {
            cli.Say.Complain("hatch: the server answered with no known failure");
            return 1;
        }

        cli.Say.Line($"recorded known failure #{recorded.Id}");
        return 0;
    }

    private async Task<int> RetireAsync(string[] args, CancellationToken ct)
    {
        string? idText = null, note = null, projectKey = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--project")
            {
                if (!TryProject(args, ref i, out projectKey)) return Usage.Refuse(cli.Say, "--project takes a key", KnownFailureUsage);
                continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal))
                return Usage.Refuse(cli.Say, $"known-failure retire does not take \"{arg}\"", KnownFailureUsage);

            if (idText is null) idText = arg;
            else if (note is null) note = arg;
            else return Usage.Refuse(cli.Say, "known-failure retire takes its note as one argument - quote it", KnownFailureUsage);
        }

        if (idText is null) return Usage.Refuse(cli.Say, "known-failure retire needs an id", KnownFailureUsage);
        if (!int.TryParse(idText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return Usage.Refuse(cli.Say, $"\"{idText}\" is not a known failure id - it is a whole number", KnownFailureUsage);

        note = note?.Trim();
        if (note is { Length: > 0 } && TooLong("note", note, KnownFailureRetireRequest.MaxNote) is { } tooLong) return tooLong;

        var project = await ResolveAsync(projectKey, ct);
        if (project is null) return 1;

        var retired = await cli.Board.RetireKnownFailureAsync(project.Id, id, string.IsNullOrEmpty(note) ? null : note, ct);
        if (retired is null)
        {
            cli.Say.Complain("hatch: the server answered with no known failure");
            return 1;
        }

        cli.Say.Line($"retired known failure #{id}");
        return 0;
    }

    private static bool TryProject(string[] args, ref int i, out string? key)
    {
        key = null;
        if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1])) return false;
        key = args[++i].Trim();
        return true;
    }

    private int? TooLong(string field, string value, int limit)
    {
        if (value.Length <= limit) return null;
        return Usage.Refuse(cli.Say, $"the {field} is {value.Length} characters; the limit is {limit}", KnownFailureUsage);
    }

    /// <summary>
    /// The project, by <c>--project</c> or else the only one the key can see;
    /// null after saying why not.
    /// </summary>
    private async Task<ProjectDto?> ResolveAsync(string? projectKey, CancellationToken ct)
    {
        var projects = await cli.Board.ProjectsAsync(ct);

        if (projectKey is not null)
        {
            var match = projects.FirstOrDefault(p => p.Key.Equals(projectKey, StringComparison.OrdinalIgnoreCase));
            if (match is null) cli.Say.Complain($"hatch: there is no project {projectKey}");
            return match;
        }

        if (projects.Count == 1) return projects[0];

        cli.Say.Complain(projects.Count == 0
            ? "hatch: this key can see no project - pass --project KEY"
            : $"hatch: this key can see {projects.Count} projects - pass --project KEY ({string.Join(", ", projects.Select(p => p.Key))})");
        return null;
    }

    private static string Day(DateTimeOffset when) =>
        when.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
